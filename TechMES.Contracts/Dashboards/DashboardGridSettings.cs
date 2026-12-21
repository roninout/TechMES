using System.Text.Json.Serialization;

namespace TechMES.Contracts.Dashboards;

/// <summary>Задаёт шаг сетки Pages. Координаты сохранённой страницы относятся к её сетке.</summary>
public sealed record DashboardGridSettings
{
    private const int LegacyColumns = 12;
    private const int LegacyRows = 100;
    private const int LegacyCellHeight = 108;

    public static DashboardGridSettings Legacy { get; } = new()
    {
        Columns = LegacyColumns,
        CellHeight = LegacyCellHeight
    };

    public int Columns { get; init; } = 24;
    public int CellHeight { get; init; } = 54;

    [JsonIgnore]
    public int Rows => LegacyRows * LegacyCellHeight / CellHeight;

    /// <summary>Допускает целые деления старой ячейки, чтобы переносить прежнюю раскладку без округления.</summary>
    public bool IsValid() =>
        Columns is >= LegacyColumns and <= 48 && Columns % LegacyColumns == 0 &&
        CellHeight is >= 18 and <= LegacyCellHeight && LegacyCellHeight % CellHeight == 0;
}
