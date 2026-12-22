using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Web.Components.Trend;
using TechMES.Contracts.Dashboards;

namespace TechMES.Web.Components.Dashboards;

internal interface IDashboardGroupedBarSeries
{
    IEnumerable<DashboardPlotPoint>? Data { get; }
}

internal sealed class DashboardBarSeries : RadzenBarSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;

    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot) ?? base.TransformValueScale(scale);

    [Parameter] public string NumberPattern { get; set; } = "0.##";

    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Data ?? [], NumberPattern);

    protected override string TooltipTitle(DashboardPlotPoint item) => item.Label;
}

internal sealed class DashboardRangeBarSeries : RadzenRangeBarSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;

    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot) ?? base.TransformValueScale(scale);

    protected override string TooltipTitle(DashboardPlotPoint item) => item.Label;
}

/// <summary>Сохраняет штатную геометрию подписей Radzen, добавляя единицу конкретной строки.</summary>
internal static class DashboardBarLabelText
{
    public static IEnumerable<ChartDataLabel> Apply(IEnumerable<ChartDataLabel> labels, IEnumerable<DashboardPlotPoint> points,
        string numberPattern)
    {
        return labels.Zip(points, (label, point) =>
        {
            if (label.Value is double number)
                label.Text = ScadaTrendChart.FormatPenValue(number, point.Row.Unit, numberPattern);
            return label;
        });
    }
}

internal sealed class DashboardStackedBarSeries : RadzenStackedBarSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern);
}

internal sealed class DashboardFullStackedBarSeries : RadzenFullStackedBarSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern);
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
    private readonly DashboardBarSettings? _settings;
    private readonly int _seriesCount;
    private readonly int _maxSeriesItems;

    private DashboardBarCategoryScale(ScaleBase scale, string[] categories, Dictionary<DashboardPlotPoint, double> offsets,
        DashboardBarSettings? settings, int seriesCount, int maxSeriesItems)
    {
        _categories = categories;
        _indices = categories.Select((category, index) => (category, index)).ToDictionary(entry => entry.category, entry => entry.index);
        _offsets = offsets;
        _settings = settings;
        _seriesCount = seriesCount;
        _maxSeriesItems = maxSeriesItems;
        Input = new ScaleRange { Start = -.5, End = categories.Length - .5 };
        Output = scale.Output;
    }

    public static ScaleBase? Center(RadzenChart? chart, ScaleBase scale, DashboardPlot plot)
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
        return new DashboardBarCategoryScale(scale, categories, offsets, plot.Bar, series.Length, series.Max(item => item.Data?.Count() ?? 0));
    }

    public override (double Start, double End, double Step) Ticks(int distance) => (Input.Start, Input.End, 1);

    public override IEnumerable<double> TickValues(int distance) =>
        Enumerable.Range(0, _categories.Length).Select(index => (double)index);

    public override object Value(double value)
    {
        var index = Math.Round(value);
        return index >= 0 && index < _categories.Length ? _categories[(int)index] : "";
    }

    public override string FormatTick(string format, object value) => value as string ?? "";

    public override double Scale(double value, bool padding = false)
    {
        var ratio = (value - Input.Start) / (Input.End - Input.Start);
        return (Output.End < Output.Start ? 1 - ratio : ratio) * OutputSize;
    }

    public override Func<TItem, double> Compose<TItem>(Func<TItem, double> selector)
    {
        // Шаг слотов Radzen равен высоте бара плюс отступ между барами.
        var band = _settings?.CategoryGap is double gap ? OutputSize / _categories.Length * (1 - gap)
            : OutputSize / (_maxSeriesItems + 2);
        var pitch = (band + BarMargin) / _seriesCount;
        if (_settings?.MaxHeight is double cap && cap > 0)
            pitch = Math.Min(pitch, cap + BarMargin);

        return item => item is DashboardPlotPoint point && _indices.TryGetValue(point.Label, out var index)
            ? Scale(index) + _offsets.GetValueOrDefault(point) * pitch
            : Scale(selector(item));
    }
}
