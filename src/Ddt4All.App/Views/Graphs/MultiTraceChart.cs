using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Ddt4All.App.Views.Graphs;

/// <summary>One trace of the <see cref="MultiTraceChart"/>. Values are oldest first and evenly spaced.</summary>
public sealed class ChartSeries
{
    public string Name { get; init; } = "";
    public string Unit { get; init; } = "";
    public Color Color { get; init; } = Colors.DodgerBlue;
    public double[] Values { get; set; } = Array.Empty<double>();
    public int Count { get; set; }
}

/// <summary>
/// Time-series chart for several live parameters. <b>Lanes</b> mode stacks one strip per trace, each with its own scale
/// (needed because lambda ~1, injection ~ms and rail pressure ~1000 bar cannot share an axis); <b>Overlay</b> mode draws
/// all traces on top of each other, each normalised to its own min..max. The x axis is "seconds ago".
/// </summary>
public sealed class MultiTraceChart : Control
{
    public static readonly StyledProperty<bool> LanesProperty = AvaloniaProperty.Register<MultiTraceChart, bool>(nameof(Lanes), true);
    public static readonly StyledProperty<double> SecondsPerSampleProperty = AvaloniaProperty.Register<MultiTraceChart, double>(nameof(SecondsPerSample), 0.1);
    public static readonly StyledProperty<IBrush?> TextBrushProperty = AvaloniaProperty.Register<MultiTraceChart, IBrush?>(nameof(TextBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<MultiTraceChart, IBrush?>(nameof(GridBrush), Brushes.LightGray);

    private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();

    static MultiTraceChart() => AffectsRender<MultiTraceChart>(LanesProperty, SecondsPerSampleProperty, TextBrushProperty, GridBrushProperty);

    public bool Lanes { get => GetValue(LanesProperty); set => SetValue(LanesProperty, value); }
    public double SecondsPerSample { get => GetValue(SecondsPerSampleProperty); set => SetValue(SecondsPerSampleProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public void SetSeries(IReadOnlyList<ChartSeries> series) { _series = series; InvalidateVisual(); }

    private static readonly Typeface Face = new(FontFamily.Default);

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        if (r.Width < 80 || r.Height < 40) return;
        var active = _series.Where(s => s.Count >= 2).ToList();
        if (active.Count == 0)
        {
            Text(ctx, "Select parameters and press Start", 12, new Point(r.Width / 2 - 100, r.Height / 2 - 8), TextBrush);
            return;
        }
        const double left = 56, right = 8, bottom = 20, top = 4;
        var plotX = left; var plotW = Math.Max(1, r.Width - left - right);
        int maxN = active.Max(s => s.Count);
        double totalSec = (maxN - 1) * Math.Max(SecondsPerSample, 0.001);
        var grid = new Pen(GridBrush, 1);

        // x axis ticks: seconds ago
        double tick = NiceStep(totalSec / 6);
        for (double t = 0; t <= totalSec + 1e-9; t += tick)
        {
            double x = plotX + plotW - plotW * t / Math.Max(totalSec, 1e-9);
            ctx.DrawLine(grid, new Point(x, top), new Point(x, r.Height - bottom));
            Text(ctx, t == 0 ? "now" : "-" + t.ToString("0.#", CultureInfo.InvariantCulture) + "s", 10, new Point(x - 14, r.Height - bottom + 3), TextBrush);
        }

        if (Lanes)
        {
            double laneH = (r.Height - top - bottom) / active.Count;
            for (int i = 0; i < active.Count; i++)
            {
                var lane = new Rect(plotX, top + i * laneH + 2, plotW, Math.Max(10, laneH - 4));
                ctx.DrawRectangle(null, grid, lane);
                Scale(active[i], out double min, out double max);
                Draw(ctx, active[i], lane, min, max, maxN);
                Text(ctx, Fmt(max), 10, new Point(2, lane.Top - 1), TextBrush);
                Text(ctx, Fmt(min), 10, new Point(2, lane.Bottom - 12), TextBrush);
                Text(ctx, active[i].Name + (active[i].Unit.Length > 0 ? $" [{active[i].Unit}]" : ""), 10, new Point(lane.Left + 6, lane.Top + 1), new SolidColorBrush(active[i].Color));
            }
        }
        else
        {
            var plot = new Rect(plotX, top, plotW, Math.Max(10, r.Height - top - bottom));
            ctx.DrawRectangle(null, grid, plot);
            foreach (var s in active) { Scale(s, out double min, out double max); Draw(ctx, s, plot, min, max, maxN); }
            Text(ctx, "max", 10, new Point(24, plot.Top), TextBrush);
            Text(ctx, "min", 10, new Point(24, plot.Bottom - 12), TextBrush);
        }
    }

    private static void Scale(ChartSeries s, out double min, out double max)
    {
        min = double.MaxValue; max = double.MinValue;
        for (int i = 0; i < s.Count; i++) { var v = s.Values[i]; if (v < min) min = v; if (v > max) max = v; }
        double span = max - min;
        if (span < 1e-9) { min -= 0.5; max += 0.5; }
        else { min -= span * 0.05; max += span * 0.05; }
    }

    /// <summary>Right-aligned: the newest sample sits at the right edge, shorter series start further in.</summary>
    private static void Draw(DrawingContext ctx, ChartSeries s, Rect area, double min, double max, int maxN)
    {
        var g = new StreamGeometry();
        double span = max - min, step = area.Width / Math.Max(1, maxN - 1);
        using (var c = g.Open())
        {
            for (int i = 0; i < s.Count; i++)
            {
                double x = area.Right - (s.Count - 1 - i) * step;
                double y = area.Bottom - area.Height * (s.Values[i] - min) / span;
                if (i == 0) c.BeginFigure(new Point(x, y), false); else c.LineTo(new Point(x, y));
            }
            c.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(s.Color), 1.6, lineJoin: PenLineJoin.Round), g);
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw))), f = raw / p;
        return (f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10) * p;
    }

    private static string Fmt(double v) => v.ToString(Math.Abs(v) >= 100 ? "0" : Math.Abs(v) >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);

    private static void Text(DrawingContext ctx, string s, double size, Point p, IBrush? brush)
    {
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush);
        ctx.DrawText(ft, p);
    }
}
