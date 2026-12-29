using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Contracts.Dashboards;
using TechMES.Web.Components.Trend;
using TechMES.Web.Settings;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Соединяет типы Radzen с полями соответствующей строки редактора.</summary>
internal static partial class DashboardPlotSeries
{
    /// <summary>Создаёт серию Radzen и передаёт ей данные и общие поля.</summary>
    public static RenderFragment Render(DashboardChartKind kind, DashboardPlotPoint[] points, string group,
        DashboardPlot plot, DashboardChartOptions options, DashboardPlotPoint? lastVisible = null,
        Action<ScaleBase, RadzenChart?>? configureColumnGap = null) => builder =>
    {
        var component = Component(kind);
        var category = DashboardPlotTypes.IsTimeSeries(kind)
            ? nameof(DashboardPlotPoint.Time)
            : DashboardPlotTypes.Get(kind).NumericX ? nameof(DashboardPlotPoint.Second) : nameof(DashboardPlotPoint.Label);
        var color = points[0].Row.Color;

        builder.OpenComponent(0, component);
        builder.AddComponentParameter(1, "Data", points);
        builder.AddComponentParameter(2, "Title", group);
        builder.AddComponentParameter(3, "CategoryProperty", category);
        builder.AddComponentParameter(4, "ValueProperty", nameof(DashboardPlotPoint.Value));
        AddSpecificParameters(builder, kind, color, points);
        if (DashboardPlotTypes.IsTimeSeries(kind))
            AddTimeSeriesParameters(builder, kind, points, group, plot, options, lastVisible);
        else if (DashboardPlotTypes.IsBand(kind))
        {
            AddBarParameters(builder, kind, points, group, plot, options);
            if (DashboardPlotTypes.IsColumn(kind))
                builder.AddComponentParameter(60, nameof(DashboardColumnSeries.ConfigureGap), configureColumnGap);
        }
        else if (kind is DashboardChartKind.Radar or DashboardChartKind.RadarColumn)
            builder.AddComponentParameter(48, "ValueFormatter", (Func<double, string>)options.FormatValue);
        else if (kind is DashboardChartKind.Heatmap or DashboardChartKind.Contour or DashboardChartKind.Bubble)
            builder.AddComponentParameter(49, "TooltipTemplate", NumericTooltip(kind, group, options));

        builder.CloseComponent();
    };

    /// <summary>Применяет контур, подписи и единицы временного пера; заливку только для Area.</summary>
    private static void AddTimeSeriesParameters(RenderTreeBuilder builder, DashboardChartKind kind, DashboardPlotPoint[] points,
        string title, DashboardPlot plot, DashboardChartOptions options, DashboardPlotPoint? lastVisible)
    {
        var row = points[0].Row;
        var lineType = row.LineStyle switch
        {
            DashboardPenLineStyle.Dashed => LineType.Dashed,
            DashboardPenLineStyle.Dotted => LineType.Dotted,
            _ => LineType.Solid
        };

        if (DashboardPlotTypes.IsArea(kind))
        {
            var fill = (plot.AreaFill ?? DashboardPlot.DefaultAreaFill(kind)) switch
            {
                DashboardAreaFill.Gradient => FillMode.Gradient,
                DashboardAreaFill.None => FillMode.None,
                _ => FillMode.Solid
            };
            builder.AddComponentParameter(37, "Fill", row.Color);
            builder.AddComponentParameter(39, "FillMode", fill);
            builder.AddComponentParameter(40, "GradientStartOpacity", .35);
            builder.AddComponentParameter(41, "GradientEndOpacity", .03);
        }

        builder.AddComponentParameter(38, "Stroke", row.Color);
        builder.AddComponentParameter(42, "LineType", lineType);
        // Step использует штатную интерполяцию Radzen без искусственных архивных точек.
        // Не передаём Smooth одновременно: его setter может заменить интерполяцию.
        if (DashboardPlotTypes.IsStep(kind))
            builder.AddComponentParameter(43, "Interpolation", Interpolation.Step);
        else
            builder.AddComponentParameter(43, "Smooth", row.Smooth);
        if (!string.IsNullOrWhiteSpace(row.Unit))
            builder.AddComponentParameter(44, "TooltipTemplate", TimeSeriesTooltip(kind, row, title, options));

        var markSinglePoint = (kind is DashboardChartKind.Area or DashboardChartKind.Line or DashboardChartKind.StepArea or DashboardChartKind.StepLine) && points.Length == 1;
        builder.AddComponentParameter(45, "ChildContent", TimeSeriesDecorations(kind, row, markSinglePoint, plot.ShowDataLabels, options, lastVisible));
    }

    /// <summary>Оставляет заголовок времени в общей подсказке Radzen и подписывает значение пера.</summary>
    private static RenderFragment<DashboardPlotPoint> TimeSeriesTooltip(DashboardChartKind kind, DashboardPlotRow row,
        string title, DashboardChartOptions options) => point => builder =>
    {
        var value = ScadaTrendChart.FormatPenValue(point.Value, row.Unit, options.NumberPattern);
        if (kind == DashboardChartKind.RangeArea)
            value += " – " + ScadaTrendChart.FormatPenValue(point.Second, row.Unit, options.NumberPattern);

        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "rz-chart-tooltip-item-content");
        builder.OpenComponent<LegendItem>(2);
        builder.AddComponentParameter(3, nameof(LegendItem.Text), title);
        builder.AddComponentParameter(4, nameof(LegendItem.Color), row.Color);
        builder.AddComponentParameter(5, nameof(LegendItem.MarkerSize), 4d);
        builder.AddComponentParameter(6, nameof(LegendItem.Clickable), false);
        builder.CloseComponent();
        builder.OpenElement(7, "span");
        builder.AddAttribute(8, "class", "rz-chart-tooltip-item-value");
        builder.AddContent(9, value);
        builder.CloseElement();
        builder.CloseElement();
    };

    /// <summary>Подписывает маркеры архива и сохраняет видимость одиночного отсчёта.</summary>
    private static RenderFragment TimeSeriesDecorations(DashboardChartKind kind, DashboardPlotRow row, bool markSinglePoint, bool showDataLabels,
        DashboardChartOptions options, DashboardPlotPoint? lastVisible) => builder =>
    {
        if (markSinglePoint)
        {
            builder.OpenComponent<RadzenMarkers>(0);
            builder.AddComponentParameter(1, nameof(RadzenMarkers.MarkerType), MarkerType.Circle);
            builder.CloseComponent();
        }

        if (showDataLabels)
        {
            builder.OpenComponent<RadzenSeriesDataLabels>(2);
            builder.AddComponentParameter(3, nameof(RadzenSeriesDataLabels.Formatter),
                (Func<object, string>)(value => value is double number
                    ? ScadaTrendChart.FormatPenValue(number, row.Unit, options.NumberPattern)
                    : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
            builder.CloseComponent();
        }
        else if (lastVisible is not null)
        {
            var text = ScadaTrendChart.FormatPenValue(lastVisible.Value, row.Unit, options.NumberPattern);
            if (kind == DashboardChartKind.RangeArea)
                text += " – " + ScadaTrendChart.FormatPenValue(lastVisible.Second, row.Unit, options.NumberPattern);

            builder.OpenComponent<TrendLastValueLabel>(4);
            builder.AddComponentParameter(5, nameof(TrendLastValueLabel.Sample), lastVisible);
            builder.AddComponentParameter(6, nameof(TrendLastValueLabel.Color), row.Color);
            builder.AddComponentParameter(7, nameof(TrendLastValueLabel.LabelText), text);
            builder.CloseComponent();
        }
    };

    /// <summary>Применяет индивидуальные цвета Bar и Column, общие настройки заливки и подписей.</summary>
    private static void AddBarParameters(RenderTreeBuilder builder, DashboardChartKind kind, DashboardPlotPoint[] points,
        string title, DashboardPlot plot, DashboardChartOptions options)
    {
        var band = plot.GetBandSettings(kind);
        var fill = band?.Fill switch
        {
            DashboardBarFill.Gradient => FillMode.Gradient,
            DashboardBarFill.None => FillMode.None,
            _ => FillMode.Solid
        };
        var colors = points.Select(point => point.Row.Color).ToArray();
        builder.AddComponentParameter(50, "Fill", colors[0]);
        builder.AddComponentParameter(51, "Fills", colors);
        builder.AddComponentParameter(52, "FillMode", fill);

        if (fill == FillMode.None)
        {
            builder.AddComponentParameter(53, "Stroke", colors[0]);
            builder.AddComponentParameter(54, "Strokes", colors);
            builder.AddComponentParameter(55, "StrokeWidth", 2d);
        }

        if (points.Any(point => !string.IsNullOrWhiteSpace(point.Row.Unit)))
            builder.AddComponentParameter(56, "TooltipTemplate", BarTooltip(kind is DashboardChartKind.RangeBar or DashboardChartKind.RangeColumn, title, options));

        if (plot.ShowDataLabels)
        {
            var position = band?.LabelPosition switch
            {
                DashboardBarLabelPosition.Top => DataLabelPosition.Top,
                DashboardBarLabelPosition.Inside => DataLabelPosition.Inside,
                DashboardBarLabelPosition.Center => DataLabelPosition.Center,
                _ => DataLabelPosition.Auto
            };
            builder.AddComponentParameter(57, "ChildContent", BarLabels(position, options, kind == DashboardChartKind.RangeBar));
        }

        if (kind != DashboardChartKind.RangeBar)
            builder.AddComponentParameter(59, "NumberPattern", options.NumberPattern);

        if (kind is DashboardChartKind.Bar or DashboardChartKind.RangeBar or DashboardChartKind.Column or DashboardChartKind.RangeColumn)
            builder.AddComponentParameter(58, nameof(DashboardBarSeries.Plot), plot);
    }

    /// <summary>Показывает категорию и единицу конкретного бара, в том числе обе границы Range Bar.</summary>
    private static RenderFragment<DashboardPlotPoint> BarTooltip(bool isRange, string title, DashboardChartOptions options) =>
        point => builder =>
        {
            var value = ScadaTrendChart.FormatPenValue(point.Value, point.Row.Unit, options.NumberPattern);
            if (isRange)
                value += " – " + ScadaTrendChart.FormatPenValue(point.Second, point.Row.Unit, options.NumberPattern);

            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "rz-chart-tooltip-title");
            builder.AddContent(2, point.Label);
            builder.CloseElement();
            builder.OpenElement(3, "label");
            builder.AddContent(4, $"{title}:");
            builder.OpenElement(5, "span");
            builder.AddAttribute(6, "class", "rz-chart-tooltip-item-value");
            builder.AddContent(7, value);
            builder.CloseElement();
            builder.CloseElement();
        };

    /// <summary>Использует положение и точность подписей из настроек графика.</summary>
    private static RenderFragment BarLabels(DataLabelPosition position, DashboardChartOptions options, bool useFormatString) => builder =>
    {
        builder.OpenComponent<RadzenSeriesDataLabels>(0);
        builder.AddComponentParameter(1, nameof(RadzenSeriesDataLabels.Position), position);
        if (useFormatString)
            builder.AddComponentParameter(2, nameof(RadzenSeriesDataLabels.FormatString), options.CompositeFormat);
        builder.CloseComponent();
    };

    /// <summary>Форматирует дополнительные числовые поля, которые Radzen не берёт из шкалы.</summary>
    private static RenderFragment<DashboardPlotPoint> NumericTooltip(DashboardChartKind kind, string group,
        DashboardChartOptions options) => point => builder =>
    {
        var x = options.FormatValue(point.Second);
        var y = options.FormatValue(point.Value);
        var extra = options.FormatValue(point.Third);
        var isBubble = kind == DashboardChartKind.Bubble;

        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "rz-chart-tooltip-title");
        builder.AddContent(2, isBubble ? x : $"{x}, {y}");
        builder.CloseElement();
        builder.OpenElement(3, "label");
        builder.AddContent(4, isBubble ? $"{group}:" : "Intensity:");
        builder.OpenElement(5, "span");
        builder.AddAttribute(6, "class", "rz-chart-tooltip-item-value");
        builder.AddContent(7, isBubble ? $"{y} | Size: {extra}" : extra);
        builder.CloseElement();
        builder.CloseElement();
    };

    /// <summary>Сопоставляет тип графика с компонентом серии Radzen.</summary>
    private static Type Component(DashboardChartKind kind) => kind switch
    {
        DashboardChartKind.Line or DashboardChartKind.StepLine or DashboardChartKind.Sparkline => typeof(RadzenLineSeries<DashboardPlotPoint>),
        DashboardChartKind.Area or DashboardChartKind.StepArea => typeof(RadzenAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.Bar => typeof(DashboardBarSeries),
        DashboardChartKind.Column => typeof(DashboardColumnSeries),
        DashboardChartKind.StackedArea => typeof(RadzenStackedAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedLine => typeof(RadzenStackedLineSeries<DashboardPlotPoint>),
        DashboardChartKind.StackedBar => typeof(DashboardStackedBarSeries),
        DashboardChartKind.NegativeStackedBar => typeof(DashboardNegativeStackedBarSeries),
        DashboardChartKind.StackedColumn => typeof(DashboardStackedColumnSeries),
        DashboardChartKind.FullStackedArea => typeof(RadzenFullStackedAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedLine => typeof(RadzenFullStackedLineSeries<DashboardPlotPoint>),
        DashboardChartKind.FullStackedBar => typeof(DashboardFullStackedBarSeries),
        DashboardChartKind.FullStackedColumn => typeof(DashboardFullStackedColumnSeries),
        DashboardChartKind.Pie => typeof(RadzenPieSeries<DashboardPlotPoint>),
        DashboardChartKind.Donut => typeof(RadzenDonutSeries<DashboardPlotPoint>),
        DashboardChartKind.Funnel => typeof(RadzenFunnelSeries<DashboardPlotPoint>),
        DashboardChartKind.Pyramid => typeof(RadzenPyramidSeries<DashboardPlotPoint>),
        DashboardChartKind.Scatter => typeof(RadzenScatterSeries<DashboardPlotPoint>),
        DashboardChartKind.Bubble => typeof(RadzenBubbleSeries<DashboardPlotPoint>),
        DashboardChartKind.RangeArea => typeof(RadzenRangeAreaSeries<DashboardPlotPoint>),
        DashboardChartKind.RangeColumn => typeof(DashboardRangeColumnSeries),
        DashboardChartKind.RangeBar => typeof(DashboardRangeBarSeries),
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
            case DashboardChartKind.Sparkline:
                builder.AddComponentParameter(5, "Stroke", color);
                break;

            case DashboardChartKind.Pie or DashboardChartKind.Donut or DashboardChartKind.Funnel or DashboardChartKind.Pyramid:
                builder.AddComponentParameter(9, "Fills", points.Select(point => point.Row.Color).ToArray());
                break;

            case DashboardChartKind.RangeArea or DashboardChartKind.RangeBar or DashboardChartKind.RangeColumn:
                builder.AddComponentParameter(10, "MinProperty", first);
                builder.AddComponentParameter(11, "MaxProperty", second);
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
