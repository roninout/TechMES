using TechMES.Contracts.Dashboards;
using static TechMES.Contracts.Dashboards.DashboardChartKind;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Семейства и иконки редактора. В MainDB сохраняется прежний конкретный тип графика.</summary>
internal static class DashboardChartCatalog
{
    public static IReadOnlyList<DashboardChartFamily> Families { get; } =
    [
        new("Trend", "\uE8E5", DashboardChartKind.Trend),
        new("Area Chart", "\uE770", Area, RangeArea, StackedArea, FullStackedArea, StepArea),
        new("Bar Chart", "\uE00D", Bar, RangeBar, StackedBar, FullStackedBar, NegativeStackedBar),
        new("Column Chart", "\uE015", Column, RangeColumn, StackedColumn, FullStackedColumn),
        new("Line Chart", "\uE922", Line, StackedLine, FullStackedLine, StepLine),
        new("Waterfall Chart", "\uEA00", Waterfall, HorizontalWaterfall),
        new("Part-to-Whole Charts", "\uF724", Pie, Donut, Funnel, Pyramid),
        new("Scatter & Bubble", "\uE268", Scatter, Bubble, Contour),
        new("Financial Charts", "\uEF92", Candlestick, Ohlc, HighLow, BoxPlot),
        new("Bullet Chart", "\uF866", Bullet),
        new("Gauges", "\uE9E4", ArcGauge, LinearGauge, RadialGauge),
        new("Heatmap", "grid_on", Heatmap),
        new("Treemap", "space_dashboard", Treemap),
        new("Sparkline", "\uF64F", Sparkline),
        new("Spider Chart", "hexagon", Radar),
        new("Radar Column Chart", "radar", RadarColumn),
        new("Sankey Diagram", "\uF38D", Sankey)
    ];

    /// <summary>Определяет семейство по сохранённому типу при открытии редактора.</summary>
    public static DashboardChartFamily GetFamily(DashboardChartKind kind) =>
        Families.First(family => family.Styles.Any(style => style.Kind == kind));
}

/// <summary>Группа вариантов с общей иконкой, выбранная в списке Type.</summary>
internal sealed class DashboardChartFamily(string title, string icon, params DashboardChartKind[] kinds)
{
    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public DashboardChartKind DefaultKind => Styles[0].Kind;
    public IReadOnlyList<DashboardChartStyle> Styles { get; } = kinds
        .Select(kind => new DashboardChartStyle(kind, DashboardPlotTypes.Get(kind).Title))
        .ToArray();
}

internal sealed record DashboardChartStyle(DashboardChartKind Kind, string Title);
