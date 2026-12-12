using System.Globalization;
using MatCloud.Core.Business;

namespace MatCloud.Pages;

/// <summary>A part of the bar of what the person keeps: one app (in its colour) or the rest together ("Andere", App null).</summary>
public sealed record UsageSegment(MyAppView? App, long Bytes, double Start, double Width)
{
    public string Name => App?.App.Name ?? "Andere";
}

/// <summary>
/// The drawing helpers of the overview and of Apps und Daten. Widths go into SVG attributes, never into a style attribute (the CSP allows no inline
/// styles), and the colour of an app comes from its <c>data-app</c> (app.css).
/// </summary>
public static class HomeUi
{
    /// <summary>How many apps the bar shows on their own; the rest is "Andere".</summary>
    public const int Segments = 5;

    // a part that keeps something is never thinner than this (in percent of the bar), else it would vanish next to a large one
    private const double MinVisible = 1.2;

    /// <summary>A share 0..1 as an SVG length in percent ("42.5%"); a share above zero is at least visible.</summary>
    public static string Percent(double share)
    {
        var percent = share <= 0 ? 0 : Math.Clamp(share * 100, MinVisible, 100);
        return percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>A number of an SVG coordinate (invariant: "12.5").</summary>
    public static string Coordinate(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// The parts of the bar in percent of its width: the largest apps on their own (<see cref="Segments"/>), the rest together. Small parts are widened to
    /// stay visible; the others give way so that the sum stays at most 100.
    /// </summary>
    public static IReadOnlyList<UsageSegment> UsageSegments(MyData data)
    {
        if (data.Bytes <= 0)
        {
            return [];
        }

        var parts = data.Apps.Where(a => a.Usage.Bytes > 0).Take(Segments).Select(a => (App: (MyAppView?)a, a.Usage.Bytes)).ToList();
        var rest = data.Bytes - parts.Sum(p => p.Bytes);
        if (rest > 0)
        {
            parts.Add((null, rest));
        }

        var widths = parts.Select(p => Math.Max(100d * p.Bytes / data.Bytes, MinVisible)).ToList();
        var over = widths.Sum() - 100;
        if (over > 0)
        {
            // take the surplus from the parts above the minimum, by their size
            var room = widths.Where(w => w > MinVisible).Sum(w => w - MinVisible);
            widths = widths.Select(w => w > MinVisible ? w - over * (w - MinVisible) / room : w).ToList();
        }

        var result = new List<UsageSegment>();
        var start = 0d;
        for (var i = 0; i < parts.Count; i++)
        {
            result.Add(new UsageSegment(parts[i].App, parts[i].Bytes, start, widths[i]));
            start += widths[i];
        }

        return result;
    }
}
