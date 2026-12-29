using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Contracts.Dashboards;
using TechMES.Web.Components.Trend;
using TechMES.Web.Settings;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Преобразует сохранённые настройки в типы параметров Radzen только для новых семейств.</summary>
internal sealed class DashboardSpecialReader(DashboardChartKind kind, DashboardSpecialSettings? settings)
{
    /// <summary>Проверяет наличие поля для выбранного стиля.</summary>
    public bool Has(string key) => DashboardSpecialOptions.For(kind).Any(option => option.Key == key);
    /// <summary>Читает строковое значение.</summary>
    public string Text(string key) => DashboardSpecialOptions.Read(kind, settings, key);
    /// <summary>Читает числовое значение независимо от локали.</summary>
    public double Number(string key) => double.Parse(Text(key), CultureInfo.InvariantCulture);
    /// <summary>Преобразует ноль в автоматический размер Radzen.</summary>
    public double? Optional(string key) => Number(key) > 0 ? Number(key) : null;
    /// <summary>Читает состояние флага.</summary>
    public bool Flag(string key) => bool.Parse(Text(key));
    /// <summary>Преобразует выбранный вариант в перечисление Radzen.</summary>
    public T Choice<T>(string key) where T : struct, Enum => Enum.Parse<T>(Text(key));

    /// <summary>Возвращает название общей серии Waterfall, сохраняя Values для пустого имени и старых плиток.</summary>
    public string WaterfallLegend()
    {
        var title = Text("LegendText").Trim();
        return string.IsNullOrEmpty(title) ? "Values" : title;
    }

    /// <summary>Не приписывает общую единицу значениям с разными единицами.</summary>
    public static string CommonUnit(IEnumerable<DashboardPlotPoint> points)
    {
        var units = points.Select(point => point.Row.Unit).Distinct().Take(2).ToArray();
        return units.Length == 1 ? units[0] : "";
    }
}

internal static partial class DashboardPlotSeries
{
    /// <summary>Отдельная реализация непроверенных типов; проверенные серии не затрагиваются.</summary>
    internal static RenderFragment RenderSpecial(DashboardChartKind kind, DashboardPlotPoint[] points, string title,
        DashboardPlot plot, DashboardChartOptions options) => builder =>
    {
        var settings = new DashboardSpecialReader(kind, plot.Special);
        var row = points[0].Row;
        var spider = kind is DashboardChartKind.Radar or DashboardChartKind.RadarColumn;
        builder.OpenComponent(0, SpecialComponent(kind));
        builder.AddComponentParameter(1, "Data", points);
        // Для Donut Title без TitleTemplate отображается как текст в отверстии.
        // Не показываем служебное Values, когда пользователь отключил Show center total.
        builder.AddComponentParameter(2, "Title", kind == DashboardChartKind.Donut ? "" : title);
        builder.AddComponentParameter(3, "CategoryProperty", kind == DashboardChartKind.Sparkline ? nameof(DashboardPlotPoint.Time) :
            DashboardPlotTypes.Get(kind).NumericX ? nameof(DashboardPlotPoint.Second) : nameof(DashboardPlotPoint.Label));
        builder.AddComponentParameter(4, "ValueProperty", nameof(DashboardPlotPoint.Value));

        if (spider)
        {
            builder.AddComponentParameter(5, "ValueFormatter", (Func<double, string>)(value =>
                ScadaTrendChart.FormatPenValue(value, DashboardSpecialReader.CommonUnit(points), options.NumberPattern)));
            builder.AddComponentParameter(6, "MarkersVisible", settings.Flag("Markers"));
            builder.AddComponentParameter(7, "MarkerSize", settings.Number("MarkerSize"));
            builder.AddComponentParameter(8, "StrokeWidth", settings.Number("StrokeWidth"));
            builder.CloseComponent();
            return;
        }

        AddSpecialFields(builder, kind, row.Color, points, settings, options);
        if (settings.Has("StrokeWidth") && kind != DashboardChartKind.Contour) builder.AddComponentParameter(40, "StrokeWidth", settings.Number("StrokeWidth"));
        if (settings.Has("Fill"))
        {
            var fill = settings.Choice<FillMode>("Fill");
            builder.AddComponentParameter(41, "FillMode", fill);
            builder.AddComponentParameter(42, "GradientStartOpacity", .8d);
            builder.AddComponentParameter(43, "GradientEndOpacity", .25d);
            if (fill == FillMode.None && kind is DashboardChartKind.Pie or DashboardChartKind.Donut or DashboardChartKind.Funnel or DashboardChartKind.Pyramid)
            {
                builder.AddComponentParameter(44, "Strokes", points.Select(point => point.Row.Color).ToArray());
                builder.AddComponentParameter(45, "StrokeWidth", 2d);
            }
        }

        builder.AddComponentParameter(46, "TooltipTemplate", SpecialTooltip(kind, options));
        if (DashboardSpecialOptions.SupportsLabels(kind))
            builder.AddComponentParameter(47, "NumberPattern", options.NumberPattern);
        if (plot.ShowDataLabels && DashboardSpecialOptions.SupportsLabels(kind) || kind is DashboardChartKind.Scatter or DashboardChartKind.Sparkline)
            builder.AddComponentParameter(48, "ChildContent", SpecialDecorations(kind, row, points.Length, plot.ShowDataLabels, settings));
        builder.CloseComponent();
    };

    /// <summary>Применяет параметры формы, цвета и данных соответствующей серии.</summary>
    private static void AddSpecialFields(RenderTreeBuilder b, DashboardChartKind kind, string color, DashboardPlotPoint[] points, DashboardSpecialReader o, DashboardChartOptions options)
    {
        // Для неизменённых привязок специальных полей используем уже существующее сопоставление.
        if (kind is not (DashboardChartKind.Candlestick or DashboardChartKind.Ohlc))
            AddSpecificParameters(b, kind, color, points);
        switch (kind)
        {
            case DashboardChartKind.Pie:
            case DashboardChartKind.Donut:
                b.AddComponentParameter(10, "Radius", o.Optional("Radius"));
                b.AddComponentParameter(11, "CornerRadius", o.Number("CornerRadius"));
                b.AddComponentParameter(12, "SegmentGap", o.Number("SegmentGap"));
                b.AddComponentParameter(13, "StartAngle", o.Number("StartAngle"));
                b.AddComponentParameter(14, "TotalAngle", o.Number("TotalAngle"));
                b.AddComponentParameter(15, "ShowTooltipOnLegend", o.Flag("LegendTooltip"));
                if (kind == DashboardChartKind.Donut)
                {
                    b.AddComponentParameter(16, "InnerRadius", o.Optional("InnerRadius"));
                    if (o.Flag("CenterTotal"))
                        b.AddComponentParameter(17, "TitleTemplate", DonutTotal(points, options));
                }
                break;
            case DashboardChartKind.Funnel:
            case DashboardChartKind.Pyramid:
                b.AddComponentParameter(10, "Inverted", o.Flag("Inverted"));
                b.AddComponentParameter(11, "ShowLabels", false);
                break;
            case DashboardChartKind.Scatter:
                b.AddComponentParameter(10, "Stroke", color);
                break;
            case DashboardChartKind.Bubble:
                b.AddComponentParameter(10, "MinSize", o.Number("MinSize"));
                b.AddComponentParameter(11, "MaxSize", o.Number("MaxSize"));
                break;
            case DashboardChartKind.HighLow:
                b.AddComponentParameter(20, "LineType", PenLineType(points[0].Row));
                break;
            case DashboardChartKind.Candlestick:
            case DashboardChartKind.Ohlc:
                b.AddComponentParameter(10, "OpenProperty", nameof(DashboardPlotPoint.Value));
                b.AddComponentParameter(11, "HighProperty", nameof(DashboardPlotPoint.Second));
                b.AddComponentParameter(12, "LowProperty", nameof(DashboardPlotPoint.Third));
                b.AddComponentParameter(13, "CloseProperty", nameof(DashboardPlotPoint.Fourth));
                b.AddComponentParameter(14, "BullStroke", o.Text("BullColor"));
                b.AddComponentParameter(15, "BearStroke", o.Text("BearColor"));
                b.AddComponentParameter(16, kind == DashboardChartKind.Candlestick ? "Width" : "TickWidth", o.Optional("Width"));
                if (kind == DashboardChartKind.Candlestick)
                {
                    b.AddComponentParameter(17, "BullFill", o.Text("BullColor"));
                    b.AddComponentParameter(18, "BearFill", o.Text("BearColor"));
                }
                break;
            case DashboardChartKind.BoxPlot:
                b.AddComponentParameter(30, "Stroke", color);
                b.AddComponentParameter(31, "Width", o.Optional("Width"));
                b.AddComponentParameter(32, "WhiskerWidth", o.Optional("WhiskerWidth"));
                b.AddComponentParameter(33, "MedianStroke", o.Text("MedianColor"));
                break;
            case DashboardChartKind.Bullet:
                b.AddComponentParameter(30, "Height", o.Optional("Width"));
                b.AddComponentParameter(31, "TargetStroke", o.Text("TargetColor"));
                b.AddComponentParameter(32, "TargetWidth", o.Number("TargetWidth"));
                b.AddComponentParameter(33, "RangeThresholds", new[] { o.Number("Range1") / 100, o.Number("Range2") / 100, 1 });
                b.AddComponentParameter(34, "RangeColors", new[] { o.Text("LowColor"), o.Text("MidColor"), o.Text("HighColor") });
                break;
            case DashboardChartKind.Waterfall:
            case DashboardChartKind.HorizontalWaterfall:
                b.AddComponentParameter(35, "PositiveFill", o.Text("PositiveColor"));
                b.AddComponentParameter(36, "NegativeFill", o.Text("NegativeColor"));
                b.AddComponentParameter(37, "SummaryFill", o.Text("SummaryColor"));
                break;
            case DashboardChartKind.Heatmap:
            case DashboardChartKind.Contour:
                b.AddComponentParameter(10, "ColorRange", IntensityColors(points, o));
                b.AddComponentParameter(11, "IntensityLabel", string.IsNullOrWhiteSpace(DashboardSpecialReader.CommonUnit(points)) ? "Intensity" :
                    $"Intensity ({DashboardSpecialReader.CommonUnit(points)})");
                if (kind == DashboardChartKind.Heatmap)
                {
                    b.AddComponentParameter(12, "CellWidth", o.Number("CellWidth"));
                    b.AddComponentParameter(13, "CellHeight", o.Number("CellHeight"));
                }
                else
                {
                    b.AddComponentParameter(12, "ShowLines", o.Flag("ShowLines"));
                    b.AddComponentParameter(13, "LineColor", o.Text("LineColor"));
                    b.AddComponentParameter(14, "LineWidth", o.Number("StrokeWidth"));
                    var min = points.Min(point => point.Third);
                    var max = points.Max(point => point.Third);
                    var levels = (int)o.Number("Levels");
                    b.AddComponentParameter(15, "LineThresholds", Enumerable.Range(1, levels).Select(index => min + (max - min) * index / (levels + 1)).Distinct().ToList());
                }
                break;
            case DashboardChartKind.Sparkline:
                b.AddComponentParameter(10, "LineType", PenLineType(points[0].Row));
                b.AddComponentParameter(11, "Smooth", points[0].Row.Smooth);
                break;
        }
    }

    /// <summary>Выбирает стиль линии пера по общему контракту.</summary>
    private static LineType PenLineType(DashboardPlotRow row) => row.LineStyle switch
    {
        DashboardPenLineStyle.Dashed => LineType.Dashed,
        DashboardPenLineStyle.Dotted => LineType.Dotted,
        _ => LineType.Solid
    };

    /// <summary>Строит непрерывные диапазоны по фактическим значениям интенсивности, включая постоянный сигнал.</summary>
    private static IList<SeriesColorRange> IntensityColors(DashboardPlotPoint[] points, DashboardSpecialReader options)
    {
        var min = points.Min(point => point.Third);
        var max = points.Max(point => point.Third);
        if (min == max) return [new SeriesColorRange { Min = min - 1, Max = max + 1, Color = options.Text("MidColor") }];
        var step = (max - min) / 3;
        return [
            new SeriesColorRange { Min = min, Max = min + step, Color = options.Text("LowColor") },
            new SeriesColorRange { Min = min + step, Max = min + 2 * step, Color = options.Text("MidColor") },
            new SeriesColorRange { Min = min + 2 * step, Max = max, Color = options.Text("HighColor") }
        ];
    }

    /// <summary>Центрирует сумму внутри контейнера отверстия, который рассчитывает Radzen с учётом размеров и легенды.</summary>
    private static RenderFragment DonutTotal(DashboardPlotPoint[] points, DashboardChartOptions options) => content =>
    {
        content.OpenElement(0, "div");
        content.AddAttribute(1, "style", "width:100%;height:100%;display:flex;align-items:center;justify-content:center;text-align:center;pointer-events:none;");
        content.AddContent(2, ScadaTrendChart.FormatPenValue(points.Sum(point => point.Value),
            DashboardSpecialReader.CommonUnit(points), options.NumberPattern));
        content.CloseElement();
    };

    /// <summary>Показывает все привязанные поля; единица относится к измеряемому значению, а не к координатам или размеру.</summary>
    private static RenderFragment<DashboardPlotPoint> SpecialTooltip(DashboardChartKind kind, DashboardChartOptions options) => point => b =>
    {
        b.OpenElement(0, "div");
        b.AddAttribute(1, "class", "rz-chart-tooltip-title");
        b.AddContent(2, kind == DashboardChartKind.Sparkline ? $"{point.Label} {point.Time.ToLocalTime():HH:mm:ss}" : point.Label);
        b.CloseElement();
        var fields = DashboardPlotTypes.Get(kind).Fields;
        for (var i = 0; i < fields.Length; i++)
        {
            var useUnit = kind switch
            {
                DashboardChartKind.Heatmap or DashboardChartKind.Contour => i == 2,
                DashboardChartKind.Scatter or DashboardChartKind.Bubble => i == 0,
                _ => true
            };
            b.OpenElement(3, "div");
            // Отличаем накопленный итог Waterfall от изменения обычной строки.
            var label = DashboardSpecialOptions.IsWaterfall(kind) && point.Summary ? "Total" : fields[i];
            b.AddContent(4, $"{label}: {ScadaTrendChart.FormatPenValue(point.Values[i], useUnit ? point.Row.Unit : "", options.NumberPattern)}");
            b.CloseElement();
        }
    };

    /// <summary>Добавляет маркеры и подписи, не подменяя геометрию серии.</summary>
    private static RenderFragment SpecialDecorations(DashboardChartKind kind, DashboardPlotRow row, int count, bool labels, DashboardSpecialReader options) => b =>
    {
        if (kind == DashboardChartKind.Scatter || kind == DashboardChartKind.Sparkline && (options.Flag("Markers") || count == 1))
        {
            b.OpenComponent<RadzenMarkers>(0);
            b.AddComponentParameter(1, "MarkerType", kind == DashboardChartKind.Scatter ? options.Choice<MarkerType>("Marker") : MarkerType.Circle);
            b.AddComponentParameter(2, "Size", kind == DashboardChartKind.Scatter ? options.Number("MarkerSize") : 4d);
            b.AddComponentParameter(3, "Fill", row.Color);
            b.CloseComponent();
        }
        if (labels && DashboardSpecialOptions.SupportsLabels(kind))
        {
            b.OpenComponent<RadzenSeriesDataLabels>(4);
            b.AddComponentParameter(5, "Position", options.Choice<DataLabelPosition>("LabelPosition"));
            b.CloseComponent();
        }
    };

    /// <summary>Использует расширенные серии только для подписей непроверенных типов.</summary>
    private static Type SpecialComponent(DashboardChartKind kind) => kind switch
    {
        DashboardChartKind.Pie => typeof(DashboardSpecialPieSeries),
        DashboardChartKind.Donut => typeof(DashboardSpecialDonutSeries),
        DashboardChartKind.Funnel => typeof(DashboardSpecialFunnelSeries),
        DashboardChartKind.Pyramid => typeof(DashboardSpecialPyramidSeries),
        DashboardChartKind.Scatter => typeof(DashboardSpecialScatterSeries),
        DashboardChartKind.Bubble => typeof(DashboardSpecialBubbleSeries),
        DashboardChartKind.Bullet => typeof(DashboardSpecialBulletSeries),
        DashboardChartKind.Waterfall => typeof(DashboardSpecialWaterfallSeries),
        DashboardChartKind.HorizontalWaterfall => typeof(DashboardSpecialHorizontalWaterfallSeries),
        DashboardChartKind.Heatmap => typeof(DashboardSpecialHeatmapSeries),
        _ => Component(kind)
    };
}
