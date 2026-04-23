using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.WebHost.UseUrls("http://+:5014");
builder.Services.AddOpenApi();

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Connection string 'Postgres' is missing.");

builder.Services.AddScoped<IDbConnection>(_ => new NpgsqlConnection(connectionString));
builder.Services.AddScoped<IErrorEventRepo, ErrorEventRepo>();
builder.Services.AddScoped<IGitService, GitService>();
builder.Services.AddScoped<GitHandler>();
builder.Services.AddScoped<IClaudeCodeFixService, ClaudeCodeFixService>();
builder.Services.AddScoped<ISlackService, SlackService>();
builder.Services.AddScoped<IJiraService, JiraService>();
builder.Services.AddHostedService<WeeklySummaryScheduler>();

var config = builder.Configuration.Get<Config>()
    ?? throw new InvalidOperationException("Configuration could not be bound.");
builder.Services.AddSingleton(config);

builder.Services.AddHttpClient("Anthropic", client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
    client.DefaultRequestHeaders.Add("x-api-key", config.Anthropic.ApiKey);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
});


var app = builder.Build();

app.UseExceptionHandler(errApp => errApp.Run(async ctx =>
{
    var logger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    logger.LogError(ex, "Unhandled exception on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { error = "An unexpected error occurred." });
}));

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

StartNgrok(config);

app.MapPost("/slack/actions", async ([FromForm] string payload, IErrorEventRepo errorEventRepo, IClaudeCodeFixService claudeCodeFixService, GitHandler gitHandler, ISlackService slackService, ILogger<Program> logger, IGitService gitService, IJiraService jiraService) =>
{
    var result = new BugAnalysisResult();

    SlackActionPayload? data;
    try { data = JsonSerializer.Deserialize<SlackActionPayload>(payload); }
    catch (JsonException ex)
    {
        logger.LogWarning(ex, "Failed to deserialize Slack payload");
        return Results.BadRequest("Invalid payload format.");
    }

    if (data is null || data.Actions is null || !data.Actions.Any())
    {
        logger.LogWarning("Slack payload had no actions");
        return Results.BadRequest("No actions in payload.");
    }

    var action = data.Actions.First();
    var errorEventId = action.Value;

    if (!int.TryParse(errorEventId, out var parsedEventId))
    {
        logger.LogWarning("Slack action value is not a valid int: {Value}", errorEventId);
        return Results.BadRequest($"Invalid event id: {errorEventId}");
    }

    var errorEvent = await errorEventRepo.GetByIdAsync(parsedEventId);
    
    if (errorEvent == null)
    {
        var idNotFoundMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.IdNotFound, result, "");
        await slackService.ReplaceMessageAsync(data.ResponseUrl, idNotFoundMessage);
        return Results.BadRequest($"Could not find error event with id: {errorEventId}");
    }
    
    if (action.ActionId == "ignore_error_event")
    {
        errorEvent.Status = ErrorEventStatus.Ignored;
        await errorEventRepo.UpdateAsync(errorEvent);
        var ignoreMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Ignored, result, "");
        await slackService.ReplaceMessageAsync(data.ResponseUrl, ignoreMessage);
        return Results.Ok($"Ignoring error event {errorEventId}");
    }
    
    var pod = config.KubernetesWatcher.Pods.FirstOrDefault(p => p.SystemId == (int)errorEvent.SystemId);
    var repoPath = pod?.RepoPath
        ?? throw new InvalidOperationException($"No pod config found for SystemId {errorEvent.SystemId}");

    try
    {
        if (config.Jira.Enabled)
        {
            var header = "🤖 Bug-Snitch: " + errorEvent.Header;
            var jiraKey = await jiraService.CreateIssueAsync(header, errorEvent.Description + $" Fixes: {errorEvent.Fixes}", pod?.FixVersion);
            if(jiraKey == null)
                return Results.BadRequest("Failed to create Jira issue");

            var sprintId = await jiraService.AddToCurrentSprintAsync(jiraKey);
            if (sprintId == null)
                return Results.BadRequest("Failed to add Jira issue to current sprint");

            await jiraService.MoveToCheckMyPrAsync(jiraKey);
            errorEvent.JiraIssueKey = jiraKey;
        }
        gitService.Checkout(repoPath, errorEvent.PullRequestId);
        var remoteBranch = (errorEvent.JiraIssueKey + "-" + errorEvent.Header)
            .Replace(" ", "-")
            .Replace("—", "-")
            .Replace("–", "-")
            .Trim('-');
        var pullRequestUrl = await gitService.Push(repoPath, result.Summary, remoteBranch, errorEvent);

        errorEvent.Status = ErrorEventStatus.Closed;
        await errorEventRepo.UpdateAsync(errorEvent);

        var successfulMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Handled, result, pullRequestUrl);
        await slackService.ReplaceMessageAsync(data.ResponseUrl, successfulMessage);
        return Results.Ok($"Handling error event {errorEventId}");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Failed to handle error event {ErrorEventId}", errorEventId);
        var failedMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Failed, result, "");
        await slackService.ReplaceMessageAsync(data.ResponseUrl, failedMessage);
        return Results.Problem("Something went wrong");
    }
}).DisableAntiforgery();

static void StartNgrok(Config config)
{
    if (!config.Ngrok.Enabled)
        return;
    
    try
    {
        Console.WriteLine("Ngrok starting on port 5014...");

        var process = new Process();
        process.StartInfo.FileName = config.Ngrok.FileName;
        process.StartInfo.WorkingDirectory = config.Ngrok.WorkingDirectory;
        process.StartInfo.Arguments = "http " + config.Ngrok.Port;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.CreateNoWindow = true;

        process.OutputDataReceived += (sender, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                Console.WriteLine(e.Data);
        };

        process.ErrorDataReceived += (sender, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                Console.WriteLine("ERROR: " + e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }
    catch (Exception ex)
    {
        Console.WriteLine("Failed to start ngrok: " + ex.Message);
    }
}

app.Run();

public partial class Program { }
