using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Model;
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

builder.Services.AddHttpClient("Anthropic", client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
    client.DefaultRequestHeaders.Add("x-api-key", builder.Configuration["Anthropic:ApiKey"] ?? string.Empty);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
});


var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapPost("/slack/actions", async ([FromForm] string payload, IErrorEventRepo errorEventRepo, IClaudeCodeFixService claudeCodeFixService, GitHandler gitHandler) =>
{
    var result = new BugAnalysisResult();
    var data = JsonSerializer.Deserialize<SlackActionPayload>(payload);
    var action = data.Actions.First();
    var errorEventId = action.Value;

    var errorEvent = await errorEventRepo.GetByIdAsync(int.Parse(errorEventId));
    var extractedLog = StackTraceParser.ExtractFiles(errorEvent.LogSnippet);
    var repoPath = LocalBase.GetRepoPath(errorEvent);
    var fileContents = await Reader.FileContents(extractedLog, repoPath, result);
    //CALL CLAUDE
    ClaudeAnalysis analysis;
    try
    {
        analysis = await claudeCodeFixService.AnalyzeAsync(errorEvent.LogSnippet, fileContents);
    }
    catch (Exception ex)
    {
        // _logger.LogError(ex, "Claude analysis failed");
        result.Errors.Add($"Claude analysis failed: {ex.Message}");
        return Results.BadRequest(result);
    }
    result.Summary = analysis.Summary;
    result.Fixes = analysis.Fixes;
    
    gitHandler.CreateNewGitBranch(repoPath, result);
    await Reader.ApplyPatches(result, repoPath);
    gitHandler.Commit(repoPath, result);
    //Update status in db. 
    //Send slack message 
    return Results.Ok($"Handling error event {errorEventId}");
}).DisableAntiforgery();

app.Run();

public class SlackActionPayload
{
    [JsonPropertyName("actions")]
    public List<SlackAction> Actions { get; set; }
}

public class SlackAction
{
    [JsonPropertyName("action_id")]
    public string ActionId { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }
}
