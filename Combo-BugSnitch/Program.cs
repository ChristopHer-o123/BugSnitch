//Läs loggar

using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.Extensions.Configuration;
using Npgsql;

var config = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json")
    .Build();

var connectionString = config.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Connection string 'Postgres' is missing from appsettings.json.");

using var connection = new NpgsqlConnection(connectionString);
var errorEventRepo = new ErrorEventRepo(connection);
await errorEventRepo.EnsureTableAsync();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var slackService = new SlackService();
KubernetesLogWatcherService k8sLogWatcher = new(errorEventRepo, slackService);
await k8sLogWatcher.ExecuteAsync(cts.Token);


//Spara logg
    //-Skapa databas
//Slack alert

//----API:et----//
//Endpoint to recieve ticket-id
//Create branch
//AI-analyze
//Commit & push
//JIRA integration.
