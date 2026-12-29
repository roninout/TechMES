using System.Globalization;

namespace TechMES.Contracts.Dashboards;

/// <summary>Сохраняемые параметры непроверенных семейств; значения хранятся независимо от библиотеки визуализации.</summary>
public sealed record DashboardSpecialSettings(Dictionary<string, string> Values);

/// <summary>Описание одного доступного параметра редактора и его допустимых значений.</summary>
public sealed record DashboardSpecialOption(string Key, string Label, string Default, string[]? Choices = null,
    double? Min = null, double? Max = null, bool Color = false)
{
    /// <summary>Ограничение длины свободного текста; null для остальных типов параметров.</summary>
    public int? MaxTextLength { get; init; }
    public bool IsText => MaxTextLength.HasValue;
    public bool IsNumber => Min.HasValue;
    public bool IsToggle => Choices is null && !IsNumber && !Color && !IsText;
}

/// <summary>Единый каталог параметров, используемый редактором, проверкой и визуализацией.</summary>
public static class DashboardSpecialOptions
{
    private static readonly DashboardSpecialOption Legend = Choice("Legend", "Legend position", "Bottom", "Bottom", "Top", "Left", "Right");
    private static readonly DashboardSpecialOption Grid = Toggle("Grid", "Show grid lines", true);
    private static readonly DashboardSpecialOption Fill = Choice("Fill", "Fill", "Solid", "Solid", "Gradient", "None");
    private static readonly DashboardSpecialOption Labels = Choice("LabelPosition", "Label position", "Auto", "Auto", "Top", "Bottom", "Inside", "Center");
    // Radzen использует радиальные позиции для Pie/Donut и вертикальные для Funnel/Pyramid.
    private static readonly DashboardSpecialOption CircularLabels = Choice("LabelPosition", "Label position", "Auto", "Auto", "Inside", "Center");
    private static readonly DashboardSpecialOption FunnelLabels = Choice("LabelPosition", "Label position", "Auto", "Auto", "Top", "Bottom", "Center");
    private static readonly DashboardSpecialOption Stroke = Number("StrokeWidth", "Stroke width", 2, 0, 12);
    private static readonly DashboardSpecialOption Width = Number("Width", "Width (0 = auto)", 0, 0, 250);
    private static readonly DashboardSpecialOption Palette = Choice("Palette", "Color scheme", "Palette", "Palette", "Pastel", "Divergent", "Monochrome");
    private static readonly DashboardSpecialOption[] Pie = [Legend, CircularLabels, Fill, Number("Radius", "Radius (0 = auto)", 0, 0, 500),
        Number("CornerRadius", "Corner radius", 0, 0, 50), Number("SegmentGap", "Segment gap", 0, 0, 20),
        Number("StartAngle", "Start angle", 90, -360, 360), Number("TotalAngle", "Total angle", 360, 1, 360),
        Toggle("LegendTooltip", "Tooltip on legend", false)];
    private static readonly DashboardSpecialOption[] XY = [Legend, Grid, Labels, Stroke,
        Toggle("ManualX", "Manual X axis", false), Number("XMin", "X min", 0, -1e12, 1e12), Number("XMax", "X max", 100, -1e12, 1e12)];
    private static readonly DashboardSpecialOption[] Intensity = [Grid, XY[4], XY[5], XY[6],
        Color("LowColor", "Low intensity", "#244d96"), Color("MidColor", "Medium intensity", "#18a6a6"),
        Color("HighColor", "High intensity", "#f5ba40")];
    private static readonly DashboardSpecialOption[] Financial = [Legend, Grid, Stroke,
        Color("BullColor", "Rising color", "#16a34a"), Color("BearColor", "Falling color", "#dc3545"), Width];
    private static readonly DashboardSpecialOption[] Waterfall = [Grid, Legend, Labels, Fill, Stroke, Width,
        new DashboardSpecialOption("LegendText", "Legend", "Values") { MaxTextLength = 120 },
        Number("CategoryGap", "Category gap", .2, 0, 1), Color("PositiveColor", "Positive color", "#16a34a"),
        Color("NegativeColor", "Negative color", "#dc3545"), Color("SummaryColor", "Total color", "#4076ed")];
    private static readonly DashboardSpecialOption[] Radar = [Legend, Palette, Stroke,
        Choice("GridShape", "Grid shape", "Polygon", "Polygon", "Circular"),
        Toggle("Markers", "Show markers", true), Number("MarkerSize", "Marker size", 5, 1, 20),
        Toggle("AxisValues", "Show axis values", true), Toggle("Tooltip", "Show tooltip", true)];
    private static readonly DashboardSpecialOption[] Gauge = [
        Choice("TickPosition", "Tick position", "Inside", "Inside", "Outside", "None"),
        Toggle("TickLabels", "Show tick labels", true), Toggle("FirstTick", "Show first tick", true),
        Toggle("LastTick", "Show last tick", true), Toggle("ShowValue", "Show value", true),
        Number("TickStep", "Tick step (0 = auto)", 0, 0, 1e12)];
    private static readonly DashboardSpecialOption[] Angles = [
        Number("StartAngle", "Start angle", -90, -360, 360), Number("EndAngle", "End angle", 90, -360, 360)];
    private static readonly Dictionary<DashboardChartKind, DashboardSpecialOption[]> Catalog = new()
    {
        [DashboardChartKind.Pie] = Pie,
        [DashboardChartKind.Donut] = [.. Pie, Number("InnerRadius", "Inner radius (0 = auto)", 0, 0, 500), Toggle("CenterTotal", "Show center total", false)],
        [DashboardChartKind.Funnel] = [Legend, FunnelLabels, Fill, Toggle("Inverted", "Inverted", false)],
        [DashboardChartKind.Pyramid] = [Legend, FunnelLabels, Fill, Toggle("Inverted", "Inverted", false)],
        [DashboardChartKind.Scatter] = [.. XY, Choice("Marker", "Marker", "Circle", "Circle", "Square", "Triangle", "Diamond"), Number("MarkerSize", "Marker size", 6, 1, 30)],
        [DashboardChartKind.Bubble] = [.. XY, Number("MinSize", "Min bubble size", 5, 1, 100), Number("MaxSize", "Max bubble size", 30, 1, 150)],
        [DashboardChartKind.HighLow] = [Legend, Grid, Stroke],
        [DashboardChartKind.Candlestick] = Financial,
        [DashboardChartKind.Ohlc] = Financial,
        [DashboardChartKind.BoxPlot] = [Legend, Grid, Stroke, Width, Number("WhiskerWidth", "Whisker width (0 = auto)", 0, 0, 250), Color("MedianColor", "Median color", "#f5ba40")],
        [DashboardChartKind.Bullet] = [Grid, Legend, Labels, Fill, Number("Width", "Height (0 = auto)", 0, 0, 250), Color("TargetColor", "Target color", "#f5ba40"),
            Number("TargetWidth", "Target width", 3, 1, 20), Number("Range1", "First threshold (%)", 33, 1, 98), Number("Range2", "Second threshold (%)", 66, 2, 99),
            Color("LowColor", "First range", "#606060"), Color("MidColor", "Second range", "#888888"), Color("HighColor", "Third range", "#b0b0b0")],
        [DashboardChartKind.Waterfall] = Waterfall,
        [DashboardChartKind.HorizontalWaterfall] = Waterfall.Select(option => option.Key == "Width" ? option with { Label = "Max height (0 = auto)" } : option).ToArray(),
        [DashboardChartKind.Heatmap] = [.. Intensity, Labels, Number("CellWidth", "Cell width (0 = auto)", 0, 0, 1e12), Number("CellHeight", "Cell height (0 = auto)", 0, 0, 1e12), Stroke],
        [DashboardChartKind.Contour] = [.. Intensity, Toggle("ShowLines", "Show contour lines", true), Number("Levels", "Contour levels", 5, 2, 20), Color("LineColor", "Contour line color", "#eeeeee"), Stroke],
        [DashboardChartKind.Radar] = Radar,
        [DashboardChartKind.RadarColumn] = Radar,
        [DashboardChartKind.Treemap] = [Number("Padding", "Tile padding", 2, 0, 20), Toggle("CategoryLabels", "Show category labels", true)],
        [DashboardChartKind.Sankey] = [Palette, Number("NodeWidth", "Node width", 18, 1, 100), Number("NodePadding", "Node padding", 10, 0, 50),
            Choice("Alignment", "Node alignment", "Justify", "Justify", "Left", "Right", "Center"), Toggle("Animated", "Animated", false)],
        [DashboardChartKind.Sparkline] = [Stroke, Toggle("Markers", "Show markers", false)],
        [DashboardChartKind.RadialGauge] = [.. Gauge, .. Angles, Number("PointerLength", "Pointer length", .8, .1, 1)],
        [DashboardChartKind.ArcGauge] = [.. Gauge, .. Angles, Number("ArcHeight", "Arc thickness (%)", 20, 1, 100)],
        [DashboardChartKind.LinearGauge] = [.. Gauge, Choice("Orientation", "Orientation", "Horizontal", "Horizontal", "Vertical"),
            Choice("Pointer", "Pointer type", "Arrow", "Arrow", "Bar", "Line"), Number("PointerSize", "Pointer size", 12, 1, 80), Toggle("Reversed", "Reversed", false)]
    };

    /// <summary>Возвращает только применимые к выбранному стилю параметры.</summary>
    public static IReadOnlyList<DashboardSpecialOption> For(DashboardChartKind kind) => Catalog.GetValueOrDefault(kind) ?? [];

    /// <summary>Определяет отдельную группу ещё не проверенных типов.</summary>
    public static bool IsSpecial(DashboardChartKind kind) => Catalog.ContainsKey(kind);

    /// <summary>Определяет оба направления каскадной диаграммы.</summary>
    public static bool IsWaterfall(DashboardChartKind kind) =>
        kind is DashboardChartKind.Waterfall or DashboardChartKind.HorizontalWaterfall;

    /// <summary>Определяет семейство диаграмм долей целого.</summary>
    public static bool IsPartToWhole(DashboardChartKind kind) =>
        kind is DashboardChartKind.Pie or DashboardChartKind.Donut or DashboardChartKind.Funnel or DashboardChartKind.Pyramid;

    /// <summary>Преобразует неподдерживаемую старую позицию в Auto, сохраняя прежнее поведение Radzen.</summary>
    public static string NormalizeLabelPosition(DashboardChartKind kind, string value) =>
        IsPartToWhole(kind) && !For(kind).First(option => option.Key == "LabelPosition").Choices!.Contains(value)
            ? "Auto" : value;

    /// <summary>Разрешает прямое чтение значений для графиков снимка, но не для архивного Sparkline.</summary>
    public static bool SupportsRuntime(DashboardChartKind kind) => DashboardPlotTypes.IsBand(kind) || IsSpecial(kind) && kind != DashboardChartKind.Sparkline;

    /// <summary>Определяет графики с независимой историей каждого пера.</summary>
    public static bool UsesHistory(DashboardChartKind kind) => DashboardPlotTypes.IsTimeSeries(kind) || kind == DashboardChartKind.Sparkline;

    /// <summary>Определяет компоненты, поддерживающие подписи значений.</summary>
    public static bool SupportsLabels(DashboardChartKind kind) => For(kind).Any(option => option.Key == Labels.Key) || kind == DashboardChartKind.Treemap;

    /// <summary>Читает сохранённое значение либо значение по умолчанию; сетка Waterfall всегда включена.</summary>
    public static string Read(DashboardChartKind kind, DashboardSpecialSettings? settings, string key)
    {
        if (IsWaterfall(kind) && key == "Grid")
            return bool.TrueString;

        var value = settings?.Values?.GetValueOrDefault(key) ?? For(kind).First(option => option.Key == key).Default;
        return key == "LabelPosition" ? NormalizeLabelPosition(kind, value) : value;
    }

    /// <summary>Принимает ранее сохранённые позиции Part-to-Whole, не предлагая их в новом редакторе.</summary>
    private static bool IsAllowedChoice(DashboardChartKind kind, DashboardSpecialOption option, string value) =>
        option.Choices!.Contains(value) ||
        IsPartToWhole(kind) && option.Key == "LabelPosition" && Labels.Choices!.Contains(value);

    /// <summary>Проверяет тип, диапазон и согласованность параметров до записи на сервере.</summary>
    public static string? Validate(DashboardChartKind kind, DashboardSpecialSettings? settings)
    {
        if (settings is null) return null;
        if (settings.Values is null) return "Invalid chart settings.";
        var definitions = For(kind).ToDictionary(option => option.Key);
        foreach (var (key, value) in settings.Values)
        {
            if (!definitions.TryGetValue(key, out var option) || value is null ||
                (option.IsNumber ? !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || number < option.Min || number > option.Max :
                 option.Color ? value.Length is not (7 or 9) || value[0] != '#' || !value.Skip(1).All(char.IsAsciiHexDigit) :
                 option.IsText ? value.Length > option.MaxTextLength!.Value :
                 option.IsToggle ? !bool.TryParse(value, out _) : !IsAllowedChoice(kind, option, value)))
                return $"Invalid chart setting: {key}.";
        }
        double N(string key) => double.Parse(Read(kind, settings, key), CultureInfo.InvariantCulture);
        if (definitions.ContainsKey("ManualX") && bool.Parse(Read(kind, settings, "ManualX")) && N("XMin") >= N("XMax"))
            return "X maximum must exceed X minimum.";
        if (kind == DashboardChartKind.Bubble && N("MinSize") > N("MaxSize")) return "Max bubble size must be at least min bubble size.";
        if (kind == DashboardChartKind.Bullet && N("Range1") >= N("Range2")) return "Second threshold must exceed first threshold.";
        if (definitions.ContainsKey("EndAngle") && (N("EndAngle") <= N("StartAngle") || N("EndAngle") - N("StartAngle") > 360))
            return "Gauge angle span must be greater than 0 and at most 360 degrees.";
        if (kind == DashboardChartKind.Donut && N("Radius") > 0 && N("InnerRadius") >= N("Radius"))
            return "Inner radius must be smaller than radius.";
        return null;
    }

    /// <summary>Формирует числовой параметр в независимом от локали формате.</summary>
    private static DashboardSpecialOption Number(string key, string label, double value, double min, double max) =>
        new(key, label, value.ToString(CultureInfo.InvariantCulture), Min: min, Max: max);
    /// <summary>Формирует логический параметр.</summary>
    private static DashboardSpecialOption Toggle(string key, string label, bool value) => new(key, label, value.ToString());
    /// <summary>Формирует параметр выбора из допустимых строк.</summary>
    private static DashboardSpecialOption Choice(string key, string label, string value, params string[] choices) => new(key, label, value, choices);
    /// <summary>Формирует параметр цвета.</summary>
    private static DashboardSpecialOption Color(string key, string label, string value) => new(key, label, value, Color: true);
}
