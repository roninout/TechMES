using TechMES.Contracts.Dashboards;

namespace TechMES.Web.Components.Dashboards;

/// <summary>Точка, сформированная из независимо привязанных полей архива.</summary>
internal sealed record DashboardPlotPoint(DashboardPlotRow Row, double[] Values)
{
    public DateTime Time { get; init; }
    public string Label => Row.Label;
    public string Group => Row.Group;
    public double Value => Values[0];
    public double Second => Values[1];
    public double Third => Values[2];
    public double Fourth => Values[3];
    public double Fifth => Values[4];
    public bool Summary => Row.Summary;

    /// <summary>Проверяет согласованность значений точки по правилам выбранного графика.</summary>
    public bool Fits(DashboardChartKind kind)
    {
        if (DashboardPlotTypes.Get(kind).PositiveValue)
            return Value > 0;

        return kind switch
        {
            DashboardChartKind.Bubble => Third > 0,
            DashboardChartKind.RangeArea or DashboardChartKind.RangeBar or DashboardChartKind.RangeColumn or
                DashboardChartKind.HighLow => Value <= Second,
            DashboardChartKind.Candlestick or DashboardChartKind.Ohlc =>
                Third <= Math.Min(Value, Fourth) && Second >= Math.Max(Value, Fourth),
            DashboardChartKind.BoxPlot => Value <= Second && Second <= Third && Third <= Fourth && Fourth <= Fifth,
            DashboardChartKind.Bullet => Third > 0,
            _ => true
        };
    }
}
