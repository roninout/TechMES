using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Web.Components.Trend;
using TechMES.Contracts.Dashboards;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Предоставляет исходные строки видимых серий для центрирования сгруппированных баров.</summary>
internal interface IDashboardGroupedBarSeries
{
    IEnumerable<DashboardPlotPoint>? Data { get; }
}

/// <summary>Расширяет обычные бары центрированием категорий и индивидуальными единицами подписей.</summary>
internal sealed class DashboardBarSeries : RadzenBarSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;

    /// <summary>Применяет коррекцию позиций только при разном числе видимых серий в категориях.</summary>
    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot) ?? base.TransformValueScale(scale);

    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный отступ до расчёта высоты бара, используя вертикальную шкалу категорий.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(valueScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Дополняет подписи Radzen единицами соответствующих строк, не изменяя координаты.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Data ?? [], NumberPattern);

    /// <summary>Использует название категории в заголовке подсказки.</summary>
    protected override string TooltipTitle(DashboardPlotPoint item) => item.Label;
}

/// <summary>Центрирует интервальные бары в неполностью заполненных категориях.</summary>
internal sealed class DashboardRangeBarSeries : RadzenRangeBarSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;

    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный отступ до расчёта высоты бара, используя вертикальную шкалу категорий.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(valueScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Добавляет обе границы интервала и Unit, не заменяя координаты штатной подписи Radzen.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, range: true);

    /// <summary>Применяет коррекцию позиций только при разном числе видимых серий в категориях.</summary>
    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot) ?? base.TransformValueScale(scale);

    /// <summary>Использует название категории в заголовке подсказки.</summary>
    protected override string TooltipTitle(DashboardPlotPoint item) => item.Label;
}

/// <summary>Сохраняет штатную геометрию подписей Radzen, добавляя единицу конкретной строки.</summary>
internal static class DashboardBarLabelText
{
    /// <summary>Форматирует числовые подписи с точностью из настроек Pages и Unit конкретной точки.</summary>
    public static IEnumerable<ChartDataLabel> Apply(IEnumerable<ChartDataLabel> labels, IEnumerable<DashboardPlotPoint> points,
        string numberPattern, bool range = false, bool sourceValue = false)
    {
        return labels.Zip(points, (label, point) =>
        {
            if (range)
                label.Text = ScadaTrendChart.FormatPenValue(point.Value, point.Row.Unit, numberPattern) + " – " +
                    ScadaTrendChart.FormatPenValue(point.Second, point.Row.Unit, numberPattern);
            // В нормализованной серии Radzen может вернуть процент вместо исходного значения.
            else if (sourceValue)
                label.Text = ScadaTrendChart.FormatPenValue(point.Value, point.Row.Unit, numberPattern);
            else if (label.Value is double number)
                label.Text = ScadaTrendChart.FormatPenValue(number, point.Row.Unit, numberPattern);
            return label;
        });
    }
}

/// <summary>Дополняет подписи накопительных баров, сохраняя стандартный расчёт суммы Radzen.</summary>
internal class DashboardStackedBarSeries : RadzenStackedBarSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный отступ до расчёта высоты бара, используя вертикальную шкалу категорий.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(valueScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Согласует границы порядковой шкалы с реальными категориями накопительного бара.</summary>
    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformValueScale(scale));

    /// <summary>Дополняет подписи Radzen единицами соответствующих строк, не изменяя координаты.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern);
}

/// <summary>Подписывает исходные значения сегментов при сохранении нормализации геометрии до 100%.</summary>
internal sealed class DashboardFullStackedBarSeries : RadzenFullStackedBarSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный отступ до расчёта высоты бара, используя вертикальную шкалу категорий.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(valueScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Согласует границы порядковой шкалы с реальными категориями накопительного бара.</summary>
    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformValueScale(scale));

    /// <summary>Дополняет подписи Radzen единицами соответствующих строк, не изменяя координаты.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern);
}

/// <summary>Исправляет границы категорий Radzen для накопительных горизонтальных баров.</summary>
internal static class DashboardStackedBarCategoryScale
{
    /// <summary>Восстанавливает диапазон от начала первой полосы до конца последней полосы категорий.</summary>
    public static ScaleBase FitBandDomain(ScaleBase scale)
    {
        // При объединении разреженных серий новая категория временно имеет индекс -1.
        // Radzen включает его во входной диапазон, хотя штатные Ticks начинаются с -0.5.
        // Из-за этого ось X появляется выше нижней границы области построения.
        // Сохраняем исходную порядковую шкалу, исправляя только границы её диапазона.
        var (start, end, _) = scale.Ticks(100);
        scale.Input = new ScaleRange { Start = start, End = end };
        return scale;
    }
}

/// <summary>
/// Сдвигает позиции точек, когда категории заполнены не всеми сериями.
/// Метки оси остаются в центре категории. Radzen использует скорректированную позицию для бара, подписи и подсказки.
/// </summary>
internal sealed class DashboardBarCategoryScale : ScaleBase
{
    public const int BarMargin = 10;

    private readonly string[] _categories;
    private readonly Dictionary<string, int> _indices;
    private readonly Dictionary<DashboardPlotPoint, double> _offsets;
    private readonly DashboardBandSettings? _settings;
    private readonly double? _maxSize;
    private readonly int _seriesCount;
    private readonly int _maxSeriesItems;

    /// <summary>Сохраняет исходную область вывода и формирует индексы и смещения категорий.</summary>
    private DashboardBarCategoryScale(ScaleBase scale, string[] categories, Dictionary<DashboardPlotPoint, double> offsets,
        DashboardBandSettings? settings, double? maxSize, int seriesCount, int maxSeriesItems)
    {
        _categories = categories;
        _indices = categories.Select((category, index) => (category, index)).ToDictionary(entry => entry.category, entry => entry.index);
        _offsets = offsets;
        _settings = settings;
        _maxSize = maxSize;
        _seriesCount = seriesCount;
        _maxSeriesItems = maxSeriesItems;
        Input = new ScaleRange { Start = -.5, End = categories.Length - .5 };
        Output = scale.Output;
    }

    /// <summary>Рассчитывает смещения только для категорий с отсутствующими видимыми сериями.</summary>
    public static ScaleBase? Center(RadzenChart? chart, ScaleBase scale, DashboardPlot plot, bool isColumn = false)
    {
        if (scale is DashboardBarCategoryScale)
            return scale;

        var series = chart?.GetSeries().Where(item => item.Visible).OfType<IDashboardGroupedBarSeries>().ToArray();
        if (series is not { Length: > 1 })
            return null;

        var groups = series.SelectMany((item, index) => (item.Data ?? []).Select(point => (point, index)))
            .GroupBy(entry => entry.point.Label).ToArray();
        var offsets = new Dictionary<DashboardPlotPoint, double>(ReferenceEqualityComparer.Instance);
        var shifted = false;

        foreach (var category in groups)
        {
            var slots = category.GroupBy(entry => entry.index).ToArray();
            if (slots.Length == series.Length)
                continue;

            shifted = true;
            for (var index = 0; index < slots.Length; index++)
            {
                // Переносим бар из общего слота серии в слот среди видимых баров этой категории.
                var displacement = index - (slots.Length - 1) / 2d - (slots[index].Key - (series.Length - 1) / 2d);
                foreach (var entry in slots[index])
                    offsets[entry.point] = displacement;
            }
        }

        if (!shifted)
            return null;

        var visibleCategories = groups.Select(group => group.Key).ToHashSet();
        var categories = plot.Rows.Select(row => row.Label).Where(visibleCategories.Contains).Distinct().ToArray();
        return new DashboardBarCategoryScale(scale, categories, offsets, isColumn ? plot.Column : plot.Bar,
            isColumn ? plot.Column?.MaxWidth : plot.Bar?.MaxHeight, series.Length, series.Max(item => item.Data?.Count() ?? 0));
    }

    /// <summary>Задаёт границы порядковой шкалы с шагом в одну категорию.</summary>
    public override (double Start, double End, double Step) Ticks(int distance) => (Input.Start, Input.End, 1);

    /// <summary>Возвращает индексы центров категорий для подписей оси.</summary>
    public override IEnumerable<double> TickValues(int distance) =>
        Enumerable.Range(0, _categories.Length).Select(index => (double)index);

    /// <summary>Возвращает название категории по её индексу.</summary>
    public override object Value(double value)
    {
        var index = Math.Round(value);
        return index >= 0 && index < _categories.Length ? _categories[(int)index] : "";
    }

    /// <summary>Отображает строковое название категории без числового форматирования.</summary>
    public override string FormatTick(string format, object value) => value as string ?? "";

    /// <summary>Преобразует индекс категории в координату внутри области построения.</summary>
    public override double Scale(double value, bool padding = false)
    {
        var ratio = (value - Input.Start) / (Input.End - Input.Start);
        return (Output.End < Output.Start ? 1 - ratio : ratio) * OutputSize;
    }

    /// <summary>Учитывает индивидуальное смещение бара, оставляя общий центр категории неизменным.</summary>
    public override Func<TItem, double> Compose<TItem>(Func<TItem, double> selector)
    {
        // Шаг слотов Radzen равен высоте бара плюс отступ между барами.
        var band = _settings?.CategoryGap is double gap ? OutputSize / _categories.Length * (1 - gap)
            : OutputSize / (_maxSeriesItems + 2);
        var margin = (double)BarMargin;
        if (_settings?.CategoryGapPixels is double pixels)
        {
            // Используем те же размер полосы и межсерийный отступ, что и штатные Options.
            var step = OutputSize / _categories.Length;
            var layout = DashboardColumnOptions.ResolvePixelGap(step, pixels, _seriesCount);
            band = step * (1 - layout.Gap);
            margin = layout.Margin;
        }

        var pitch = (band + margin) / _seriesCount;
        if (_maxSize is double cap && cap > 0)
            pitch = Math.Min(pitch, cap + margin);

        return item => item is DashboardPlotPoint point && _indices.TryGetValue(point.Label, out var index)
            ? Scale(index) + _offsets.GetValueOrDefault(point) * pitch
            : Scale(selector(item));
    }
}
