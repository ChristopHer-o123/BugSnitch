using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.Extensions.Configuration;
using Npgsql;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .Build();

var config = configuration.Get<Config>()
    ?? throw new InvalidOperationException("Configuration could not be bound.");

var connectionString = config.ConnectionStrings.Postgres;

using var connection = new NpgsqlConnection(connectionString);
var errorEventRepo = new ErrorEventRepo(connection);
await errorEventRepo.EnsureTableAsync();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var slackService = new SlackService(config);
KubernetesLogWatcherService k8sLogWatcher = new(errorEventRepo, slackService, config);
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