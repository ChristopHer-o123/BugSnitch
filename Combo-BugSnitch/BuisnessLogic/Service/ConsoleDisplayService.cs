using System.Collections.Concurrent;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class ConsoleDisplayService
{
    private readonly string[] _columnNames;
    private readonly ConcurrentQueue<(string text, bool isError)>[] _buffers;
    private readonly List<string>[] _snapshots;
    private const int MaxLines = 30;

    public ConsoleDisplayService(IEnumerable<string> podNames)
    {
        _columnNames = new[] { "Internal" }.Concat(podNames).ToArray();
        _buffers = _columnNames.Select(_ => new ConcurrentQueue<(string, bool)>()).ToArray();
        _snapshots = _columnNames.Select(_ => new List<string>()).ToArray();
    }

    // columnIndex 0 = Internal, 1..N = pods
    public void AddLine(int columnIndex, string text, bool isError = false)
    {
        if (columnIndex < 0 || columnIndex >= _buffers.Length) return;
        _buffers[columnIndex].Enqueue((text, isError));
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await AnsiConsole.Live(BuildTable())
            .AutoClear(false)
            .Overflow(VerticalOverflow.Ellipsis)
            .Cropping(VerticalOverflowCropping.Bottom)
            .StartAsync(async ctx =>
            {
                while (!ct.IsCancellationRequested)
                {
                    var anyNew = DrainQueues();
                    if (anyNew)
                    {
                        ctx.UpdateTarget(BuildTable());
                    }

                    try { await Task.Delay(100, ct); }
                    catch (OperationCanceledException) { break; }
                }
            });
    }

    private bool DrainQueues()
    {
        var anyNew = false;
        for (var i = 0; i < _buffers.Length; i++)
        {
            while (_buffers[i].TryDequeue(out var item))
            {
                var markup = item.isError
                    ? $"[red]{Markup.Escape(item.text)}[/]"
                    : Markup.Escape(item.text);

                _snapshots[i].Add(markup);
                if (_snapshots[i].Count > MaxLines)
                    _snapshots[i].RemoveAt(0);
                anyNew = true;
            }
        }
        return anyNew;
    }

    private Table BuildTable()
    {
        var terminalWidth = Console.WindowWidth > 10 ? Console.WindowWidth : 200;
        var podCount = _columnNames.Length - 1;
        // Borders: 1 left + 1 right + 1 separator per column gap = _columnNames.Length + 1 total
        var usable = terminalWidth - _columnNames.Length - 1;
        var internalWidth = (int)(usable * 0.30);
        var podWidth = podCount > 0 ? (usable - internalWidth) / podCount : internalWidth;

        var table = new Table()
            .Border(TableBorder.Rounded);

        for (var i = 0; i < _columnNames.Length; i++)
        {
            var width = i == 0 ? internalWidth : podWidth;
            table.AddColumn(new TableColumn($"[bold]{Markup.Escape(_columnNames[i])}[/]").Width(width).NoWrap());
        }

        var cells = _snapshots.Select(lines =>
        {
            var content = lines.Count > 0
                ? string.Join("\n", Enumerable.Reverse(lines))
                : "[dim](waiting for logs...)[/]";
            return (IRenderable)new Markup(content);
        }).ToArray();

        table.AddRow(cells);
        return table;
    }
}
