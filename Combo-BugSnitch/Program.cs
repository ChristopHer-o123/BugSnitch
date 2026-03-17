using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Data;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .Build();

var config = configuration.Get<Config>()
    ?? throw new InvalidOperationException("Configuration could not be bound.");

var services = new ServiceCollection();
services.AddSingleton(config);
services.AddSingleton<IConfiguration>(configuration);
services.AddLogging(b => b.AddConsole());
services.AddScoped<IDbConnection>(_ => new NpgsqlConnection(config.ConnectionStrings.Postgres));
services.AddScoped<IErrorEventRepo, ErrorEventRepo>();
services.AddScoped<IGitService, GitService>();
services.AddScoped<GitHandler>();
services.AddScoped<IClaudeCodeFixService, ClaudeCodeFixService>();
services.AddScoped<SlackService>();
services.AddScoped<KubernetesLogWatcherService>();
services.AddHttpClient("Anthropic", client =>
{
    client.BaseAddress = new Uri("https://api.anthropic.com/v1/");
    client.DefaultRequestHeaders.Add("x-api-key", config.Anthropic.ApiKey);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
});

await using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();

var errorEventRepo = scope.ServiceProvider.GetRequiredService<IErrorEventRepo>();
await errorEventRepo.EnsureTableAsync();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var k8sLogWatcher = scope.ServiceProvider.GetRequiredService<KubernetesLogWatcherService>();
await k8sLogWatcher.ExecuteAsync(cts.Token);


//Spara logg                            DONE
// - Skapa databas                      DONE
//Slack alert                           DONE
//Appsettings! 

//----API:et----//
//Endpoint to recieve ticket-id         DONE
//--Handle or ignore--
//Get the errorEvent                    DONE
//Create branch                         DONE
//AI-analyze                            DONE (With mock)
//Commit & push                         DONE (Commit)
//Auto-create jira pull-request-stage 
//--Slack message--

//JIRA integration.


//Read Combo client
    //Handle extracted data
    //handle basePath 