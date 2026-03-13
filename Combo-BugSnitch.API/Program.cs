using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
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

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapPost("/slack/actions", async ([FromForm] string payload, IErrorEventRepo errorEventRepo, IClaudeCodeFixService claudeCodeFixService, GitHandler gitHandler, ISlackService slackService, ILogger<Program> logger) =>
{
    var result = new BugAnalysisResult();
    var data = JsonSerializer.Deserialize<SlackActionPayload>(payload);
    var action = data.Actions.First();
    var errorEventId = action.Value;
    var errorEvent = await errorEventRepo.GetByIdAsync(int.Parse(errorEventId));


    if (errorEvent == null)
    {
        var idNotFoundMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.IdNotFound, result);
        await slackService.ReplaceMessageAsync(data.ResponseUrl, idNotFoundMessage);
        return Results.BadRequest($"Could not find error event with id: {errorEventId}");
    }
    
 
    if (action.ActionId == "ignore_error_event")
    {
        errorEvent.Status = ErrorEventStatus.Ignored;
        await errorEventRepo.UpdateAsync(errorEvent);
        var ignoreMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Ignored, result);
        await slackService.ReplaceMessageAsync(data.ResponseUrl, ignoreMessage);
        return Results.Ok($"Ignoring error event {errorEventId}");
    }

    //Handle code (If cation value = Handle error)
    var extractedLog = StackTraceParser.ExtractFiles(errorEvent.LogSnippet);
    var repoPath = LocalBase.GetRepoPath(errorEvent);
    var fileContents = await ReaderWriter.FileContents(extractedLog, repoPath, result);
    ClaudeAnalysis analysis;
    try
    {
        analysis = await claudeCodeFixService.AnalyzeAsync(errorEvent.LogSnippet, fileContents);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Claude analysis failed: {ex.Message}");
        result.Errors.Add($"Claude analysis failed: {ex.Message}");
        return Results.BadRequest(result);
    }
    result.Summary = analysis.Summary;
    result.Fixes = analysis.Fixes;
    
    try
    {
        gitHandler.CreateNewGitBranch(repoPath, result);
        await ReaderWriter.ApplyPatches(result, repoPath);
        await gitHandler.Commit(repoPath, result);

        errorEvent.Status = ErrorEventStatus.Closed;
        await errorEventRepo.UpdateAsync(errorEvent);

        var successfulMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Handled, result);
        await slackService.ReplaceMessageAsync(data.ResponseUrl, successfulMessage);
        return Results.Ok($"Handling error event {errorEventId}");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Failed to handle error event {ErrorEventId}", errorEventId);
        var failedMessage = BugHandler.CreateBugDescription(errorEvent, slackReponseType.Failed, result);
        await slackService.ReplaceMessageAsync(data.ResponseUrl, failedMessage);
        return Results.Problem("Something went wrong");
    }
}).DisableAntiforgery();

app.Run();

public class SlackActionPayload
{
    [JsonPropertyName("actions")]
    public List<SlackAction> Actions { get; set; }

    [JsonPropertyName("container")]
    public SlackContainer Container { get; set; }

    [JsonPropertyName("response_url")]
    public string ResponseUrl { get; set; }
}

public class SlackContainer
{
    [JsonPropertyName("channel_id")]
    public string ChannelId { get; set; }

    [JsonPropertyName("message_ts")]
    public string MessageTs { get; set; }
}

public class SlackAction
{
    [JsonPropertyName("action_id")]
    public string ActionId { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }
}
