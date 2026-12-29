using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Contracts.Dashboards;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Центрирует обычные колонки и добавляет единицы измерения к подписям.</summary>
internal sealed class DashboardColumnSeries : RadzenColumnSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный зазор по окончательному размеру оси до вычисления геометрии Radzen.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(categoryScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Центрирует неполные группы и нормализует границы категорий остальных колонок.</summary>
    public override ScaleBase TransformCategoryScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot, isColumn: true) ??
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformCategoryScale(scale));

    /// <summary>Сохраняет положение штатных подписей и выводит единицу каждой строки.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Data ?? [], NumberPattern);
}

/// <summary>Центрирует интервальные колонки и подписывает обе границы диапазона.</summary>
internal sealed class DashboardRangeColumnSeries : RadzenRangeColumnSeries<DashboardPlotPoint>, IDashboardGroupedBarSeries
{
    [Parameter, EditorRequired] public DashboardPlot Plot { get; set; } = default!;
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный зазор по окончательному размеру оси до вычисления геометрии Radzen.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(categoryScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Применяет ту же порядковую шкалу, что и для обычных вертикальных колонок.</summary>
    public override ScaleBase TransformCategoryScale(ScaleBase scale) =>
        DashboardBarCategoryScale.Center(Chart, scale, Plot, isColumn: true) ??
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformCategoryScale(scale));

    /// <summary>Форматирует нижнюю и верхнюю границы интервала с единицей измерения.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, range: true);
}

/// <summary>Накопительные колонки с индивидуальными подписями и корректной шкалой категорий.</summary>
internal sealed class DashboardStackedColumnSeries : RadzenStackedColumnSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный зазор по окончательному размеру оси до вычисления геометрии Radzen.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(categoryScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Исключает фиктивный индекс -1 из границ разреженной порядковой шкалы.</summary>
    public override ScaleBase TransformCategoryScale(ScaleBase scale) =>
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformCategoryScale(scale));

    /// <summary>Рассчитывает автоматическую шкалу по суммам реальных категорий.</summary>
    public override ScaleBase TransformValueScale(ScaleBase scale) =>
        DashboardSignedStackScale.Apply(Chart, scale);

    /// <summary>Подписывает исходные значения и единицы сегментов.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern);
}

/// <summary>Нормализованные колонки с корректной порядковой шкалой и исходными значениями Labels.</summary>
internal sealed class DashboardFullStackedColumnSeries : RadzenFullStackedColumnSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    [Parameter] public Action<ScaleBase, RadzenChart?>? ConfigureGap { get; set; }

    /// <summary>Применяет пиксельный зазор по окончательному размеру оси до вычисления геометрии Radzen.</summary>
    public override RenderFragment Render(ScaleBase categoryScale, ScaleBase valueScale)
    {
        ConfigureGap?.Invoke(categoryScale, Chart);
        return base.Render(categoryScale, valueScale);
    }

    /// <summary>Согласует границы оси X с полосами категорий.</summary>
    public override ScaleBase TransformCategoryScale(ScaleBase scale) =>
        DashboardStackedBarCategoryScale.FitBandDomain(base.TransformCategoryScale(scale));

    /// <summary>Выводит исходные значения с Unit, сохраняя нормализацию высоты сегментов Radzen.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Двусторонний накопительный Bar с отрицательными и положительными суммами.</summary>
internal sealed class DashboardNegativeStackedBarSeries : DashboardStackedBarSeries
{
    /// <summary>Формирует границы числовой оси из фактических положительных и отрицательных сумм.</summary>
    public override ScaleBase TransformCategoryScale(ScaleBase scale) =>
        DashboardSignedStackScale.Apply(Chart, scale);
}

/// <summary>Вычисляет диапазон накопительных серий по названию категории, а не по индексу строки.</summary>
internal static class DashboardSignedStackScale
{
    /// <summary>Учитывает видимые серии, раздельно складывая значения каждого знака в каждой категории.</summary>
    public static ScaleBase Apply(RadzenChart? chart, ScaleBase scale)
    {
        var points = chart?.GetSeries().Where(series => series.Visible)
            .OfType<CartesianSeries<DashboardPlotPoint>>().SelectMany(series => series.Data ?? []) ?? [];
        var groups = points.GroupBy(point => point.Label).ToArray();
        if (groups.Length > 0)
        {
            var min = groups.Min(group => group.Sum(point => Math.Min(0, point.Value)));
            var max = groups.Max(group => group.Sum(point => Math.Max(0, point.Value)));
            scale.Input.MergeWidth(new ScaleRange { Start = min, End = max });
        }

        return scale;
    }
}
