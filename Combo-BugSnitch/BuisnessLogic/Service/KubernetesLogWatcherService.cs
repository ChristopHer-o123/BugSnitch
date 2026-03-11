using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class KubernetesLogWatcherService(IErrorEventRepo errorEventRepo, SlackService slackService)
{
    private static readonly Regex KubectlPrefixPattern = new(@"^\[.+?\] ", RegexOptions.Compiled);
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var message = $"""
                       * 🟢 BugSnitch detected exception in pod logs 🟢 *
                       "*────────────────────────────────*"
                       *Stacktrace:* fail: Combo.Api.Global.PipelineBehaviors.ExceptionHandlingMiddleware[0]
                       An unhandled exception has occurred.
                       System.InvalidOperationException: Sequence contains no elements
                          at System.Linq.ThrowHelper.ThrowNoElementsException()
                          at Dapper.SqlMapper.ThrowZeroRows(Row row) in /_/Dapper/SqlMapper.cs:line 1233
                          at Dapper.SqlMapper.QueryRowAsync[T](IDbConnection cnn, Row row, Type effectiveType, CommandDefinition command) in /_/Dapper/SqlMapper.Async.cs:line 488
                          at Combo.Api.Features.Advertisement.Queries.GetAdvertisement.Handler.GetPropertyObject(GetAdvertisement request) in /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:line 199
                          at Combo.Api.Features.Advertisement.Queries.GetAdvertisement.Handler.Handle(GetAdvertisement request, CancellationToken cancellationToken) in /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:line 107
                          at Combo.Api.Features.Advertisement.Advertisement.GetAdvertisement(Int32 propertyObjectId) in /src/Combo.Api/Features/PropertyObject/Advertisement/AdvertisementController.cs:line 29
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ActionMethodExecutor.TaskOfIActionResultExecutor.Execute(ActionContext actionContext, IActionResultTypeMapper mapper, ObjectMethodExecutor executor, Object controller, Object[] arguments)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.<InvokeActionMethodAsync>g__Logged|12_1(ControllerActionInvoker invoker)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.<InvokeNextActionFilterAsync>g__Awaited|10_0(ControllerActionInvoker invoker, Task lastTask, State next, Scope scope, Object state, Boolean isCompleted)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.Rethrow(ActionExecutedContextSealed context)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.Next(State& next, Scope& scope, Object& state, Boolean& isCompleted)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.<InvokeInnerFilterAsync>g__Awaited|13_0(ControllerActionInvoker invoker, Task lastTask, State next, Scope scope, Object state, Boolean isCompleted)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ResourceInvoker.<InvokeFilterPipelineAsync>g__Awaited|20_0(ResourceInvoker invoker, Task lastTask, State next, Scope scope, Object state, Boolean isCompleted)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ResourceInvoker.<InvokeAsync>g__Logged|17_1(ResourceInvoker invoker)
                          at Microsoft.AspNetCore.Mvc.Infrastructure.ResourceInvoker.<InvokeAsync>g__Logged|17_1(ResourceInvoker invoker)
                          at Microsoft.AspNetCore.Routing.EndpointMiddleware.<Invoke>g__AwaitRequestTask|7_0(Endpoint endpoint, Task requestTask, ILogger logger)
                          at Microsoft.AspNetCore.Authorization.AuthorizationMiddleware.Invoke(HttpContext context)
                          at Microsoft.AspNetCore.Authentication.AuthenticationMiddleware.Invoke(HttpContext context)
                          at Combo.Api.Global.PipelineBehaviors.TransactionMiddleware.InvokeAsync(HttpContext context, IDbConnection dbConnection) in /src/Combo.Api/Global/PipelineBehaviors/TransactionMiddleware.cs:line 27
                          at Combo.Api.Global.PipelineBehaviors.ExceptionHandlingMiddleware.Invoke(HttpContext context) in /src/Combo.Api/Global/PipelineBehaviors/ExceptionHandlingMiddleware.cs:line 22
                       
                       "*────────────────────────────────*"
                       """;
        await slackService.SendMessageAsync("test", 1);

        
        var ns = "default";
        var selector = "app=combo-api";

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StreamLogsAsync(ns, selector, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"kubectl stream ended unexpectedly — restarting in 15s: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }

    private async Task StreamLogsAsync(string ns, string selector, CancellationToken ct)
    {
        var args = BuildKubectlArgs(ns, selector);
        var psi = new ProcessStartInfo("kubectl", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start kubectl process.");

        Console.WriteLine($"kubectl started (PID {process.Id}) — args: {args}");

        await using var _ = ct.Register(() =>
        {
            if (!process.HasExited)
            {
                Console.WriteLine($"Killing kubectl process {process.Id}");
                process.Kill();
            }
        });

        StringBuilder currentBlock = null;
        var inFailBlock = false;

        while (!ct.IsCancellationRequested)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct);
            if (line is null) break;

            var logLine = KubectlPrefixPattern.Replace(line, string.Empty);

            var isNewLogEntry = logLine.StartsWith("fail:") || logLine.StartsWith("info:") ||
                                logLine.StartsWith("warn:") || logLine.StartsWith("dbug:") ||
                                logLine.StartsWith("crit:");

            if (logLine.StartsWith("fail:"))
            {
                if (currentBlock != null)
                    await HandleExceptionBlockAsync(currentBlock.ToString());

                currentBlock = new StringBuilder();
                inFailBlock = true;
            }
            else if (isNewLogEntry)
            {
                if (inFailBlock && currentBlock != null)
                {
                    await HandleExceptionBlockAsync(currentBlock.ToString());
                    currentBlock = null;
                    Console.ResetColor();
                }
                inFailBlock = false;
            }

            if (inFailBlock)
                Console.ForegroundColor = ConsoleColor.Red;
            
            Console.WriteLine($"{DateTime.Now} {logLine}");

            if (currentBlock != null)
                currentBlock.AppendLine(logLine);
        }
        Console.ResetColor();

        if (currentBlock != null)
        {
            await HandleExceptionBlockAsync(currentBlock.ToString());
        }

        await process.WaitForExitAsync(ct);
    }

    private async Task HandleExceptionBlockAsync(string errorLog)
    {
        ErrorEvent ev = new ErrorEvent
        {
            ErrorHash = null,
            CreatedAt = DateTime.Now,
            LogSnippet = errorLog,
            JiraIssueKey = null,
            PullRequestId = null,
            Status = ErrorEventStatus.Open
        };
        
        var message = $"""
                       * 🟢 BugSnitch detected exception in pod logs 🟢 *
                       "*────────────────────────────────*"
                       *Stacktrace:* {errorLog}
                       "*────────────────────────────────*"
                       """;

        await errorEventRepo.AddAsync(ev);
        await slackService.SendMessageAsync(message, ev.Id);

        Console.WriteLine();
        Console.WriteLine("----- Exception detected in pod logs — sent message to slack -----");
        Console.WriteLine();
    }

    private string BuildKubectlArgs(string ns, string selector)
    {
        var maxRequests = 10;
        var args = $"logs -f -n {ns} --all-containers --prefix --max-log-requests={maxRequests}";

        if (!string.IsNullOrWhiteSpace(selector))
            args += $" -l {selector}";

        return args;
    }
}
