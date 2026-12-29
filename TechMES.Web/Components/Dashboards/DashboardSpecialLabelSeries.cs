using Microsoft.AspNetCore.Components;
using Radzen.Blazor;
using Radzen.Blazor.Rendering;
using TechMES.Web.Components.Trend;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Форматирует подписи Pie с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialPieSeries : RadzenPieSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Donut с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialDonutSeries : RadzenDonutSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Funnel с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialFunnelSeries : RadzenFunnelSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Pyramid с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialPyramidSeries : RadzenPyramidSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Scatter с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialScatterSeries : RadzenScatterSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Bubble с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialBubbleSeries : RadzenBubbleSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Bullet с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialBulletSeries : RadzenBulletSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Waterfall с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialWaterfallSeries : RadzenWaterfallSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи HorizontalWaterfall с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialHorizontalWaterfallSeries : RadzenHorizontalWaterfallSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        DashboardBarLabelText.Apply(base.GetDataLabels(offsetX, offsetY, position), Items, NumberPattern, sourceValue: true);
}

/// <summary>Форматирует подписи Heatmap с единицей конкретного пера, сохраняя позиции Radzen.</summary>
internal sealed class DashboardSpecialHeatmapSeries : RadzenHeatmapSeries<DashboardPlotPoint>
{
    [Parameter] public string NumberPattern { get; set; } = "0.##";

    /// <summary>Добавляет Unit к значениям подписей.</summary>
    public override IEnumerable<ChartDataLabel> GetDataLabels(double offsetX, double offsetY, DataLabelPosition position) =>
        base.GetDataLabels(offsetX, offsetY, position).Zip(Items, (label, point) => { label.Text = ScadaTrendChart.FormatPenValue(point.Third, point.Row.Unit, NumberPattern); return label; });
}
