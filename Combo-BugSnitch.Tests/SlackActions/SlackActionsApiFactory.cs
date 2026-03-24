using System.Data;
using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace Combo_BugSnitch.Tests.SlackActions;

public class SlackActionsApiFactory : WebApplicationFactory<Program>
{
    public IErrorEventRepo Repo       { get; } = Substitute.For<IErrorEventRepo>();
    public ISlackService   Slack      { get; } = Substitute.For<ISlackService>();
    public IGitService     Git        { get; } = Substitute.For<IGitService>();
    public IJiraService    Jira       { get; } = Substitute.For<IJiraService>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"]    = "Host=localhost;Database=test",
                ["Jira:Enabled"]                  = "false",
                ["Ngrok:Enabled"]                 = "false",
                ["Anthropic:ApiKey"]              = "test-key",
                ["Anthropic:Model"]               = "claude-test",
                ["Anthropic:UseMock"]             = "true",
                ["Slack:WebhookUrl"]              = "https://hooks.slack.com/test",
                ["Slack:BotToken"]                = "xoxb-test",
                ["Slack:Channel"]                 = "test",
                ["Slack:Enabled"]                 = "false",
                ["AzureDevOps:Pat"]               = "test",
                ["AzureDevOps:Organization"]      = "test",
                ["AzureDevOps:Project"]           = "test",
                ["AzureDevOps:RepositoryName"]    = "test",
                ["KubernetesWatcher:Git:Commit"]  = "false",
                ["KubernetesWatcher:Git:Push"]    = "false",
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbConnection>();
            services.AddScoped<IDbConnection>(_ => Substitute.For<IDbConnection>());

            services.RemoveAll<IErrorEventRepo>();
            services.AddScoped(_ => Repo);

            services.RemoveAll<ISlackService>();
            services.AddScoped(_ => Slack);

            services.RemoveAll<IGitService>();
            services.AddScoped(_ => Git);

            services.RemoveAll<IJiraService>();
            services.AddScoped(_ => Jira);
        });
    }
}
