using Spectre.Console;
using Spectre.Console.Rendering;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class MultiColumnConsole
{
    public record LogLine(string Text, bool IsError);

    public class ColumnBuffer(int capacity)
    {
        private readonly Queue<LogLine> _lines = new();
        private readonly object _lock = new();

        public void Add(string text, bool isError = false)
        {
            lock (_lock)
            {
                if (_lines.Count >= capacity) _lines.Dequeue();
                _lines.Enqueue(new LogLine(text, isError));
            }
        }

        public LogLine[] GetLines(int max)
        {
            lock (_lock)
            {
                var all = _lines.ToArray();
                return all.Length <= max ? all : all[^max..];
            }
        }
    }

    private readonly ColumnBuffer _systemBuffer = new(200);
    private readonly Dictionary<string, ColumnBuffer> _podColumns;
    private readonly string[] _columnOrder;

    public MultiColumnConsole(IEnumerable<string> podColumnNames)
    {
        _columnOrder = podColumnNames.ToArray();
        _podColumns = _columnOrder.ToDictionary(n => n, _ => new ColumnBuffer(500));
    }

    public void WriteSystem(string line) => _systemBuffer.Add(line);

    public void Write(string columnName, string line, bool isError = false)
    {
        if (_podColumns.TryGetValue(columnName, out var buf))
            buf.Add(line, isError);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var allLayouts = new[] { new Layout("System").Ratio(1) }
            .Concat(_columnOrder.Select(name => new Layout(name).Ratio(2)))
            .ToArray();

        var root = new Layout("Root").SplitColumns(allLayouts);

        try
        {
            await AnsiConsole.Live(root).StartAsync(async ctx =>
            {
                while (!ct.IsCancellationRequested)
                {
                    Refresh(root, ctx);
                    try { await Task.Delay(150, ct); }
                    catch (OperationCanceledException) { break; }
                }
                Refresh(root, ctx);
            });
        }
        catch (OperationCanceledException) { }
    }

    private void Refresh(Layout root, LiveDisplayContext ctx)
    {
        var contentHeight = Math.Max(1, Console.WindowHeight - 4);
        root["System"].Update(RenderPanel(_systemBuffer, "System", contentHeight));
        foreach (var name in _columnOrder)
            root[name].Update(RenderPanel(_podColumns[name], name, contentHeight));
        ctx.Refresh();
    }

    private static IRenderable RenderPanel(ColumnBuffer buffer, string title, int maxLines)
    {
        var lines = buffer.GetLines(maxLines);
        Array.Reverse(lines); // newest first — prevents clipping at bottom
        var content = lines.Length == 0
            ? new Markup("[grey]Waiting for logs...[/]")
            : new Markup(string.Join("\n", lines.Select(l =>
                l.IsError
                    ? $"[red]{Markup.Escape(l.Text)}[/]"
                    : Markup.Escape(l.Text))));

        return new Panel(content)
            .Header($"[bold]{Markup.Escape(title)}[/]")
            .Expand()
            .BorderColor(Color.Grey23);
    }
}
