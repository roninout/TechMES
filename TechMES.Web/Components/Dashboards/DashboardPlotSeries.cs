using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Radzen.Blazor;
using TechMES.Contracts.Dashboards;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Соединяет типы Radzen с полями соответствующей строки редактора.</summary>
internal static class DashboardPlotSeries
{
    /// <summary>Создаёт серию Radzen и передаёт ей данные и общие поля.</summary>
    public static RenderFragment Render(DashboardChartKind kind, DashboardPlotPoint[] points, string group) => builder =>
    {
        var component = Component(kind);
        var category = DashboardPlotTypes.IsArea(kind)
            ? nameof(DashboardPlotPoint.Time)
            : DashboardPlotTypes.Get(kind).NumericX ? nameof(DashboardPlotPoint.Second) : nameof(DashboardPlotPoint.Label);
        var color = points[0].Row.Color;

        builder.OpenComponent(0, component);
        builder.AddComponentParameter(1, "Data", points);
        builder.AddComponentParameter(2, "Title", group);
        builder.AddComponentParameter(3, "CategoryProperty", category);
        builder.AddComponentParameter(4, "ValueProperty", nameof(DashboardPlotPoint.Value));
        AddSpecificParameters(builder, kind, color, points);
        if (kind == DashboardChartKind.Area && points.Length == 1)
            builder.AddComponentParameter(37, "ChildContent", SinglePointMarker);

        builder.CloseComponent();
    };

    /// <summary>Отмечает одиночную точку, когда архив пока не даёт построить область.</summary>
    private static RenderFragment SinglePointMarker => builder =>
    {
        builder.OpenComponent<RadzenMarkers>(0);
        builder.AddComponentParameter(1, nameof(RadzenMarkers.MarkerType), MarkerType.Circle);
        builder.CloseComponent();
    };

    /// <summary>Сопоставляет тип графика с компонентом серии Radzen.</summary>
    private static Type Component(DashboardChartKind kind) => kind switch
    {
        DashboardChartKind.Line or DashboardChartKind.Sparkline => typeof(RadzenLineSeries<DashboardPlotPoint>),
        DashboardChartKind.Area => typeof(RadzenAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.Bar => typeof(RadzenBarSeries<DashboardPlotPoint>),
        DashboardChartKind.Column => typeof(RadzenColumnSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedArea => typeof(RadzenStackedAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedLine => typeof(RadzenStackedLineSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedBar => typeof(RadzenStackedBarSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedColumn => typeof(RadzenStackedColumnSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedArea => typeof(RadzenFullStackedAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedLine => typeof(RadzenFullStackedLineSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedBar => typeof(RadzenFullStackedBarSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedColumn => typeof(RadzenFullStackedColumnSeries<DashboardPlotPoint>),
        DashboardChartKind.Pie => typeof(RadzenPieSeries<DashboardPlotPoint>),
        DashboardChartKind.Donut => typeof(RadzenDonutSeries<DashboardPlotPoint>),
        DashboardChartKind.Funnel => typeof(RadzenFunnelSeries<DashboardPlotPoint>),
        DashboardChartKind.Pyramid => typeof(RadzenPyramidSeries<DashboardPlotPoint>),
        DashboardChartKind.Scatter => typeof(RadzenScatterSeries<DashboardPlotPoint>),
        DashboardChartKind.Bubble => typeof(RadzenBubbleSeries<DashboardPlotPoint>),
        DashboardChartKind.RangeArea => typeof(RadzenRangeAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.RangeColumn => typeof(RadzenRangeColumnSeries<DashboardPlotPoint>),
        DashboardChartKind.RangeBar => typeof(RadzenRangeBarSeries<DashboardPlotPoint>),
        DashboardChartKind.HighLow => typeof(RadzenHighLowSeries<DashboardPlotPoint>),
        DashboardChartKind.Candlestick => typeof(RadzenCandlestickSeries<DashboardPlotPoint>),
        DashboardChartKind.Ohlc => typeof(RadzenOhlcSeries<DashboardPlotPoint>),
        DashboardChartKind.BoxPlot => typeof(RadzenBoxPlotSeries<DashboardPlotPoint>),
        DashboardChartKind.Bullet => typeof(RadzenBulletSeries<DashboardPlotPoint>),
        DashboardChartKind.Waterfall => typeof(RadzenWaterfallSeries<DashboardPlotPoint>),
        DashboardChartKind.HorizontalWaterfall => typeof(RadzenHorizontalWaterfallSeries<DashboardPlotPoint>),
        DashboardChartKind.Heatmap => typeof(RadzenHeatmapSeries<DashboardPlotPoint>),
        DashboardChartKind.Contour => typeof(RadzenContourSeries<DashboardPlotPoint>),
        DashboardChartKind.Radar => typeof(RadzenSpiderSeries<DashboardPlotPoint>),
        DashboardChartKind.RadarColumn => typeof(RadzenSpiderColumnSeries<DashboardPlotPoint>),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Передаёт в серию Radzen поля, специфичные для её типа.</summary>
    private static void AddSpecificParameters(
        RenderTreeBuilder builder, DashboardChartKind kind, string color, DashboardPlotPoint[] points)
    {
        const string first = nameof(DashboardPlotPoint.Value), second = nameof(DashboardPlotPoint.Second);
        const string third = nameof(DashboardPlotPoint.Third), fourth = nameof(DashboardPlotPoint.Fourth);
        switch (kind)
        {
            case DashboardChartKind.Line or DashboardChartKind.Sparkline or
                 DashboardChartKind.StackedLine or DashboardChartKind.FullStackedLine:
                builder.AddComponentParameter(5, "Stroke", color);
                break;

            case DashboardChartKind.Area:
                builder.AddComponentParameter(38, "Fill", color);
                builder.AddComponentParameter(39, "Stroke", color);
                builder.AddComponentParameter(40, "FillMode", FillMode.Gradient);
                builder.AddComponentParameter(41, "GradientStartOpacity", .35);
                builder.AddComponentParameter(42, "GradientEndOpacity", .03);
                break;

            case DashboardChartKind.StackedArea or DashboardChartKind.FullStackedArea:
                builder.AddComponentParameter(6, "Fill", color);
                builder.AddComponentParameter(7, "Stroke", color);
                break;

            case DashboardChartKind.Column or DashboardChartKind.Bar or DashboardChartKind.StackedBar or
                 DashboardChartKind.StackedColumn or DashboardChartKind.FullStackedBar or DashboardChartKind.FullStackedColumn:
                builder.AddComponentParameter(8, "Fill", color);
                break;

            case DashboardChartKind.Pie or DashboardChartKind.Donut or DashboardChartKind.Funnel or DashboardChartKind.Pyramid:
                builder.AddComponentParameter(9, "Fills", points.Select(point => point.Row.Color).ToArray());
                break;

            case DashboardChartKind.RangeArea or DashboardChartKind.RangeBar or DashboardChartKind.RangeColumn:
                builder.AddComponentParameter(10, "MinProperty", first);
                builder.AddComponentParameter(11, "MaxProperty", second);
                builder.AddComponentParameter(12, "Fill", color);
                break;

            case DashboardChartKind.HighLow:
                builder.AddComponentParameter(13, "LowProperty", first);
                builder.AddComponentParameter(14, "HighProperty", second);
                builder.AddComponentParameter(15, "Stroke", color);
                break;

            case DashboardChartKind.Candlestick or DashboardChartKind.Ohlc:
                builder.AddComponentParameter(16, "OpenProperty", first);
                builder.AddComponentParameter(17, "HighProperty", second);
                builder.AddComponentParameter(18, "LowProperty", third);
                builder.AddComponentParameter(19, "CloseProperty", fourth);
                builder.AddComponentParameter(20, "BullStroke", color);
                break;

            case DashboardChartKind.BoxPlot:
                builder.AddComponentParameter(21, "LowerWhiskerProperty", first);
                builder.AddComponentParameter(22, "LowerQuartileProperty", second);
                builder.AddComponentParameter(23, "MedianProperty", third);
                builder.AddComponentParameter(24, "UpperQuartileProperty", fourth);
                builder.AddComponentParameter(25, "UpperWhiskerProperty", nameof(DashboardPlotPoint.Fifth));
                builder.AddComponentParameter(26, "Fill", color);
                break;

            case DashboardChartKind.Bullet:
                builder.AddComponentParameter(27, "TargetProperty", second);
                builder.AddComponentParameter(28, "MaxProperty", third);
                builder.AddComponentParameter(29, "Fill", color);
                break;

            case DashboardChartKind.Bubble:
                builder.AddComponentParameter(30, "SizeProperty", third);
                builder.AddComponentParameter(31, "Fill", color);
                break;

            case DashboardChartKind.Scatter:
                builder.AddComponentParameter(32, "Fill", color);
                break;

            case DashboardChartKind.Waterfall or DashboardChartKind.HorizontalWaterfall:
                builder.AddComponentParameter(33, "SummaryProperty", nameof(DashboardPlotPoint.Summary));
                break;

            case DashboardChartKind.Heatmap or DashboardChartKind.Contour:
                builder.AddComponentParameter(34, "IntensityProperty", third);
                break;

            case DashboardChartKind.Radar:
                builder.AddComponentParameter(35, "Stroke", color);
                break;

            case DashboardChartKind.RadarColumn:
                builder.AddComponentParameter(36, "Fill", color);
                break;
        }
    }
}
