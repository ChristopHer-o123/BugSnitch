using Combo_BugSnitch.BuisnessLogic.Repo;
using Cronos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class WeeklySummaryScheduler : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly Config _config;
    private readonly ILogger<WeeklySummaryScheduler> _logger;

    public WeeklySummaryScheduler(IServiceScopeFactory scopeFactory, Config config, ILogger<WeeklySummaryScheduler> logger)
    {
        _scopeFactory = scopeFactory;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_config.Summary.Enabled)
        {
            _logger.LogInformation("[WeeklySummary] Disabled via config; scheduler exiting.");
            return;
        }

        TimeZoneInfo tz;
        CronExpression schedule;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(_config.Summary.TimeZone);
            schedule = CronExpression.Parse(_config.Summary.Cron);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[WeeklySummary] Invalid config (TimeZone={Tz}, Cron={Cron}). Scheduler exiting.",
                _config.Summary.TimeZone, _config.Summary.Cron);
            return;
        }

        _logger.LogInformation("[WeeklySummary] Scheduler started. Cron='{Cron}' TimeZone='{Tz}'",
            _config.Summary.Cron, _config.Summary.TimeZone);

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            var next = schedule.GetNextOccurrence(now, tz);
            if (next is null)
            {
                _logger.LogWarning("[WeeklySummary] Cron produced no next occurrence. Scheduler exiting.");
                return;
            }

            var delay = next.Value - now;
            _logger.LogInformation("[WeeklySummary] Next run at {Next:yyyy-MM-dd HH:mm:ss zzz} (in {Delay}).",
                TimeZoneInfo.ConvertTime(next.Value, tz), delay);

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            await RunOnceAsync(stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IErrorEventRepo>();
            var slack = scope.ServiceProvider.GetRequiredService<ISlackService>();

            var to = DateTime.UtcNow;
            var from = to.AddDays(-7);
            var summary = await repo.GetWeeklySummaryAsync(from, to);
            await slack.SendWeeklySummaryAsync(summary);
            _logger.LogInformation("[WeeklySummary] Sent summary for {From:yyyy-MM-dd} → {To:yyyy-MM-dd}", from, to);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[WeeklySummary] Failed to build/send weekly summary.");
        }
    }
}
