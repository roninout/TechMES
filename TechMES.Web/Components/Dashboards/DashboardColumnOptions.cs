using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Преобразует Category Gap из пикселей в долю полосы, которую ожидает библиотека Radzen.</summary>
public sealed class DashboardColumnOptions : RadzenColumnOptions
{
    [Parameter] public double? LegacyCategoryGap { get; set; }
    [Parameter] public double? PixelGap { get; set; }

    /// <summary>Следит за исходными настройками, а не за вычисленным зазором, чтобы не запускать повторные рендеры.</summary>
    protected override bool ShouldRefreshChart(ParameterView parameters) =>
        base.ShouldRefreshChart(parameters) ||
        DidParameterChange(parameters, nameof(LegacyCategoryGap), LegacyCategoryGap) ||
        DidParameterChange(parameters, nameof(PixelGap), PixelGap);

    /// <summary>В режиме Auto или старых долей восстанавливает штатные настройки Radzen.</summary>
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (PixelGap is null)
        {
            CategoryGap = LegacyCategoryGap;
            Margin = DashboardBarCategoryScale.BarMargin;
        }
    }

    /// <summary>Обновляет штатные параметры перед отрисовкой серии по актуальной шкале категорий.</summary>
    internal void ApplyPixelGap(ScaleBase scale, double pixels, int slots)
    {
        var step = Math.Abs(scale.Scale(1, true) - scale.Scale(0, true));
        var layout = ResolvePixelGap(step, pixels, slots);
        CategoryGap = layout.Gap;
        Margin = layout.Margin;
    }

    /// <summary>Вычисляет зазор и межсерийное расстояние с учётом доступной ширины для всех колонок.</summary>
    internal static (double Gap, double Margin) ResolvePixelGap(double step, double pixels, int slots)
    {
        if (!double.IsFinite(step) || step <= 0)
            return (0, 0);

        slots = Math.Max(slots, 1);
        // Не допускаем отрицательной ширины колонок, если задан слишком большой зазор
        // или при уменьшении плитки не помещаются стандартные отступы по 10 px.
        var minimumBand = Math.Min(step, slots);
        var band = Math.Max(minimumBand, step - Math.Max(0, pixels));
        var margin = slots > 1
            ? Math.Min(DashboardBarCategoryScale.BarMargin, (band - minimumBand) / (slots - 1))
            : DashboardBarCategoryScale.BarMargin;
        return (1 - band / step, margin);
    }
}
