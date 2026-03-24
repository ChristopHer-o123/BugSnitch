using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;
using Combo_BugSnitch.BuisnessLogic.Service;
using NSubstitute;
using Xunit;
using Xunit.Abstractions;

namespace Combo_BugSnitch.Tests;

public class HandleExceptionBlockTests(ITestOutputHelper output)
{
    private const string FakeExceptionLog = """
        fail: Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware[1]
              An unhandled exception has occurred while executing the request.
              System.InvalidOperationException: Sequence contains no elements
                 at Dapper.SqlMapper.QueryFirstAsync[T](IDbConnection cnn, String sql, Object param, IDbTransaction transaction, Nullable`1 commandTimeout, Nullable`1 commandType) in /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:line 107
                 at Combo.Api.Features.PropertyObject.Advertisement.Queries.GetAdvertisement.Handler.Handle(Query request, CancellationToken cancellationToken) in /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:line 45
                 at MediatR.Mediator.Send[TResponse](IRequest`1 request, CancellationToken cancellationToken)
        """;

    [Fact]
    public async Task HandleExceptionBlockAsync_WithMockData_PopulatesErrorEvent()
    {
        // --- Arrange ---
        var repo       = Substitute.For<IErrorEventRepo>();
        var slack      = Substitute.For<ISlackService>();
        var claude     = Substitute.For<IClaudeCodeFixService>();
        var gitService = Substitute.For<IGitService>();

        repo.ErrorSlipAlreadyExits(Arg.Any<string>()).Returns(false);

        var mockAnalysis = new ClaudeAnalysis
        {
            Header      = "InvalidOperationException in GetAdvertisement.Handle — missing advert row",
            Summary     = "QueryFirstAsync throws when no RentalAdvert row matches the given PropertyObjectId.",
            Description = "What happened: Dapper's QueryFirstAsync threw because no matching row was found.\n" +
                          "Root cause: QueryFirstAsync requires at least one result; the advert is missing or expired.\n" +
                          "Affected file(s): /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:107\n" +
                          "Suggested fix: Switch to QueryFirstOrDefaultAsync and guard against null before accessing the result.",
            Level  = "high",
            Fixes  =
            [
                new FileFix
                {
                    FilePath    = "/src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs",
                    Explanation = "Use QueryFirstOrDefaultAsync to avoid throwing on empty result set.",
                    Patches     = [new CodePatch { OldCode = "QueryFirstAsync", NewCode = "QueryFirstOrDefaultAsync" }]
                }
            ]
        };

        claude.AnalyzeAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>())
              .Returns(mockAnalysis);

        var config = new Config
        {
            Anthropic = new Anthropic { UseMock = true, Model = "claude-sonnet-4-6", ApiKey = "test" },
            BugReport = new BugReport
            {
                ContainerSourcePrefix  = "/src/",
                LocalServerBasePath    = "",
                LocalClientBasePath    = "",
                LocalBrBasePath        = ""
            },
            KubernetesWatcher = new KubernetesWatcher
            {
                Git = new Git { Commit = false, Push = false }
            },
            Slack = new Slack { Enabled = "false" }
        };

        var gitHandler = new GitHandler(gitService, config);
        var consoleDisplay = new ConsoleDisplayService(["combo-api"]);
        var sut = new KubernetesLogWatcherService(repo, slack, config, claude, gitHandler, gitService, consoleDisplay);

        var pod = new PodConfig
        {
            Name          = "combo-api",
            LabelSelector = "app=combo-api",
            RepoPath      = "",
            Language      = "csharp",
            SystemId      = 1
        };

        // --- Act ---
        await sut.HandleExceptionBlockAsync(FakeExceptionLog, pod);

        // --- Assert & display ---
        await repo.Received(1).AddAsync(Arg.Do<ErrorEvent>(ev =>
        {
            output.WriteLine("=== ErrorEvent saved to DB ===");
            output.WriteLine($"Header:      {ev.Header}");
            output.WriteLine($"Summary:     {ev.Summary}");
            output.WriteLine($"Description: {ev.Description}");
            output.WriteLine($"Level:       {ev.CriticalLevel}");
            output.WriteLine($"GitBranch:   {ev.PullRequestId ?? "(none)"}");
            output.WriteLine($"Fixes:       {ev.Fixes}");
            output.WriteLine($"SystemId:    {ev.SystemId}");
            output.WriteLine($"Status:      {ev.Status}");
            output.WriteLine($"CreatedAt:   {ev.CreatedAt}");

            Assert.NotEmpty(ev.Header);
            Assert.NotEmpty(ev.Summary);
            Assert.NotEmpty(ev.Description);
            Assert.Equal("high", ev.CriticalLevel);
            Assert.Equal(1, ev.Fixes);
        }));

        await slack.Received(1).SendMessageAsync(
            Arg.Do<string>(msg =>
            {
                output.WriteLine("");
                output.WriteLine("=== Slack message ===");
                output.WriteLine(msg);
            }),
            Arg.Any<int>(),
            Arg.Any<bool>());
    }
}
