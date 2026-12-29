namespace TechMES.Contracts.Dashboards;

public enum DashboardChartKind
{
    Trend,
    Line,
    Area,
    Column,
    Bar,
    StackedColumn,
    StackedBar,
    StackedLine,
    StackedArea,
    FullStackedColumn,
    FullStackedBar,
    FullStackedLine,
    FullStackedArea,
    Pie,
    Donut,
    Funnel,
    Pyramid,
    Scatter,
    Bubble,
    RangeArea,
    RangeBar,
    RangeColumn,
    HighLow,
    Candlestick,
    Ohlc,
    BoxPlot,
    Bullet,
    Waterfall,
    HorizontalWaterfall,
    Heatmap,
    Contour,
    Radar,
    RadarColumn,
    Treemap,
    Sankey,
    Sparkline,
    RadialGauge,
    LinearGauge,
    ArcGauge,
    NegativeStackedBar,
    StepLine,
    StepArea
}

public enum DashboardAggregation { Last, Minimum, Maximum, Average, Runtime }

public enum DashboardAreaFill { Gradient, Solid, None }
public enum DashboardBarFill { Gradient, Solid, None }
public enum DashboardBarLabelPosition { Auto, Top, Inside, Center }

/// <summary>Общие параметры подписей, легенды и заливки Bar и Column.</summary>
public record DashboardBandSettings
{
    public string Legend { get; init; } = "";
    public DashboardBarFill Fill { get; init; } = DashboardBarFill.Solid;
    public DashboardBarLabelPosition LabelPosition { get; init; }
    public double? CategoryGap { get; init; }
}

/// <summary>Настройки горизонтальных баров с ограничением высоты.</summary>
public sealed record DashboardBarSettings : DashboardBandSettings
{
    public double? MaxHeight { get; init; }
}

/// <summary>Настройки вертикальных колонок с ограничением ширины.</summary>
public sealed record DashboardColumnSettings : DashboardBandSettings
{
    public double? MaxWidth { get; init; }

    /// <summary>Отступ полосы категории в пикселях; null сохраняет прежний CategoryGap в долях или Auto.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? CategoryGapPixels { get; init; }
}

public sealed record DashboardPlot(
    int PeriodMinutes,
    DashboardAggregation Aggregation,
    double? Minimum,
    double? Maximum,
    bool ShowLegend,
    DashboardPlotRow[] Rows)
{
    public const int MaxRows = 16;
    public const int MaxTags = 40;

    public DashboardAreaFill? AreaFill { get; init; }
    public bool ShowDataLabels { get; init; }
    public DashboardBarSettings? Bar { get; init; }
    public DashboardColumnSettings? Column { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DashboardSpecialSettings? Special { get; init; }

    /// <summary>Возвращает параметры полос выбранной ориентации без изменения сохранённых Bar.</summary>
    public DashboardBandSettings? GetBandSettings(DashboardChartKind kind) =>
        DashboardPlotTypes.IsColumn(kind) ? Column : Bar;

    /// <summary>Сохраняет прежний вид областей, пока тип заливки явно не выбран.</summary>
    public static DashboardAreaFill DefaultAreaFill(DashboardChartKind kind) =>
        kind is DashboardChartKind.Area or DashboardChartKind.StepArea ? DashboardAreaFill.Gradient : DashboardAreaFill.Solid;
}

public sealed record DashboardPlotRow(string Label, string Group, string Color, string[] Tags, bool Summary)
{
    public string Unit { get; init; } = "";
    public DashboardPenLineStyle LineStyle { get; init; } = DashboardPenLineStyle.Solid;
    public bool Smooth { get; init; }
}

/// <summary>Описывает форму данных для настройки и проверки типов Radzen Charts.</summary>
public sealed record DashboardPlotType(
    string Title,
    string[] Fields,
    string? GroupLabel = null,
    bool NumericX = false,
    bool HasScale = true,
    bool IsGauge = false,
    bool PositiveValue = false,
    bool HasSummary = false);

public static class DashboardPlotTypes
{
    /// <summary>Определяет стили Area, где каждая строка задаёт отдельную временную серию.</summary>
    public static bool IsArea(DashboardChartKind kind) =>
        kind is DashboardChartKind.Area or DashboardChartKind.StepArea or DashboardChartKind.RangeArea or
            DashboardChartKind.StackedArea or DashboardChartKind.FullStackedArea;

    /// <summary>Определяет стили Line Chart, где каждое перо отображает архивный ряд.</summary>
    public static bool IsLine(DashboardChartKind kind) =>
        kind is DashboardChartKind.Line or DashboardChartKind.StepLine or DashboardChartKind.StackedLine or DashboardChartKind.FullStackedLine;

    /// <summary>Определяет ступенчатые графики, в которых сглаживание не используется.</summary>
    public static bool IsStep(DashboardChartKind kind) =>
        kind is DashboardChartKind.StepLine or DashboardChartKind.StepArea;

    /// <summary>Определяет графики с общей временной шкалой, архивными перьями и масштабированием.</summary>
    public static bool IsTimeSeries(DashboardChartKind kind) => IsArea(kind) || IsLine(kind);

    /// <summary>Определяет варианты горизонтальных баров с общими настройками.</summary>
    public static bool IsBar(DashboardChartKind kind) =>
        kind is DashboardChartKind.Bar or DashboardChartKind.RangeBar or
            DashboardChartKind.StackedBar or DashboardChartKind.FullStackedBar or DashboardChartKind.NegativeStackedBar;

    /// <summary>Определяет вертикальные колонки с общими настройками.</summary>
    public static bool IsColumn(DashboardChartKind kind) =>
        kind is DashboardChartKind.Column or DashboardChartKind.RangeColumn or
            DashboardChartKind.StackedColumn or DashboardChartKind.FullStackedColumn;

    /// <summary>Определяет графики с категориальными полосами и общим редактором перьев.</summary>
    public static bool IsBand(DashboardChartKind kind) => IsBar(kind) || IsColumn(kind);

    /// <summary>Возвращает поля и возможности графика для редактора и серверной проверки.</summary>
    public static DashboardPlotType Get(DashboardChartKind kind) => kind switch
    {
        DashboardChartKind.Trend => new("Trend", []),
        DashboardChartKind.Line => Category("Line"),
        DashboardChartKind.StepLine => Category("Step line"),
        DashboardChartKind.Area => Category("Area"),
        DashboardChartKind.StepArea => Category("Step area"),
        DashboardChartKind.Column => Category("Column"),
        DashboardChartKind.Bar => Category("Bar"),
        DashboardChartKind.StackedColumn => Category("Stacked column"),
        DashboardChartKind.StackedBar => Category("Stacked bar"),
        DashboardChartKind.NegativeStackedBar => Category("Negative stacked bar"),
        DashboardChartKind.StackedLine => Category("Stacked line"),
        DashboardChartKind.StackedArea => Category("Stacked area"),
        DashboardChartKind.FullStackedColumn => Category("100% stacked column"),
        DashboardChartKind.FullStackedBar => Category("100% stacked bar"),
        DashboardChartKind.FullStackedLine => Category("100% stacked line"),
        DashboardChartKind.FullStackedArea => Category("100% stacked area"),
        DashboardChartKind.Pie => Composition("Pie"),
        DashboardChartKind.Donut => Composition("Donut"),
        DashboardChartKind.Funnel => Composition("Funnel"),
        DashboardChartKind.Pyramid => Composition("Pyramid"),
        DashboardChartKind.Scatter => new("Scatter", ["Y", "X"], "Series", NumericX: true),
        DashboardChartKind.Bubble => new("Bubble", ["Y", "X", "Bubble size"], "Series", NumericX: true),
        DashboardChartKind.RangeArea => Interval("Range area"),
        DashboardChartKind.RangeBar => Interval("Range bar"),
        DashboardChartKind.RangeColumn => Interval("Range column"),
        DashboardChartKind.HighLow => new("High / low", ["Low", "High"], "Series"),
        DashboardChartKind.Candlestick => Financial("Candlestick"),
        DashboardChartKind.Ohlc => Financial("OHLC"),
        DashboardChartKind.BoxPlot => new("Box plot", ["Lower whisker", "Lower quartile", "Median", "Upper quartile", "Upper whisker"], "Series"),
        DashboardChartKind.Bullet => new("Bullet", ["Value", "Target", "Maximum"]),
        DashboardChartKind.Waterfall => new("Waterfall", ["Change"], HasSummary: true),
        DashboardChartKind.HorizontalWaterfall => new("Horizontal waterfall", ["Change"], HasSummary: true),
        DashboardChartKind.Heatmap => new("Heatmap", ["Y", "X", "Intensity"], NumericX: true),
        DashboardChartKind.Contour => new("Contour", ["Y", "X", "Intensity"], NumericX: true),
        DashboardChartKind.Radar => new("Radar", ["Value"], "Series", HasScale: false),
        DashboardChartKind.RadarColumn => new("Radar column", ["Value"], "Series", HasScale: false),
        DashboardChartKind.Treemap => Composition("Treemap"),
        DashboardChartKind.Sankey => new("Sankey", ["Flow"], "Target node", HasScale: false, PositiveValue: true),
        DashboardChartKind.Sparkline => new("Sparkline", ["Value"], HasScale: false),
        DashboardChartKind.RadialGauge => Gauge("Radial gauge"),
        DashboardChartKind.LinearGauge => Gauge("Linear gauge"),
        DashboardChartKind.ArcGauge => Gauge("Arc gauge"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Описывает категориальный график со значением и группировкой по сериям.</summary>
    private static DashboardPlotType Category(string title) => new(title, ["Value"], "Series");

    /// <summary>Описывает доли положительного значения без настраиваемой шкалы.</summary>
    private static DashboardPlotType Composition(string title) => new(title, ["Value"], HasScale: false, PositiveValue: true);

    /// <summary>Описывает серию, в которой каждый ряд задаёт нижнюю и верхнюю границы.</summary>
    private static DashboardPlotType Interval(string title) => new(title, ["Minimum", "Maximum"], "Series");

    /// <summary>Описывает четыре значения для свечей и OHLC.</summary>
    private static DashboardPlotType Financial(string title) => new(title, ["Open", "High", "Low", "Close"], "Series");

    /// <summary>Описывает индикатор одного значения с обязательной шкалой.</summary>
    private static DashboardPlotType Gauge(string title) => new(title, ["Value"], IsGauge: true);
}
