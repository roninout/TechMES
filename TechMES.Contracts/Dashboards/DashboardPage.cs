namespace TechMES.Contracts.Dashboards;

/// <summary>Заголовок сохранённой страницы для списка Pages.</summary>
public sealed record DashboardPageSummary(Guid Id, string Title);

/// <summary>Страница и её плитки сохраняются как одна ревизия.</summary>
public sealed record DashboardPage(Guid Id, long Revision, string Title, DashboardTile[] Tiles)
{
    public const int MaxTiles = 36;

    public DashboardGridSettings Grid { get; init; } = DashboardGridSettings.Legacy;
}

public sealed record DashboardTile(
    Guid Id, string Title, int X, int Y, int Width, int Height, DashboardTrend Trend)
{
    public DashboardChartKind Kind { get; init; }
    public DashboardPlot? Plot { get; init; }

    public const int MinimumWidth = 3;
    public const int MinimumHeight = 3;
}

public sealed record DashboardTrend(
    int PeriodMinutes, bool AutoScale, double? Minimum, double? Maximum, DashboardPen[] Pens)
{
    /// <summary>Скрывает календарь, кнопку Live и навигатор истории в плитке Pages.</summary>
    public bool HideHistoryControls { get; init; }

    /// <summary>Скрывает элементы анализа и дополнительные линии тренда в плитке Pages.</summary>
    public bool HideTrendlines { get; init; }

    public const int MaxPens = 8;
    public const int MaxPeriodMinutes = 1440;
}

public enum DashboardPenLineStyle { Solid, Dashed, Dotted }

public sealed record DashboardPen(string Tag, string Label, string Color, bool Area)
{
    public const int MaxUnitLength = 32;

    /// <summary>Единица измерения, которую график показывает рядом со значением пера.</summary>
    public string Unit { get; init; } = "";
    public DashboardPenLineStyle LineStyle { get; init; } = DashboardPenLineStyle.Solid;
    public bool Smooth { get; init; }
}

/// <summary>Версия API Pages, защищающая новые настройки от чтения и перезаписи старой сборкой.</summary>
public static class DashboardApiContract
{
    public const string Root = "api/dashboards";
    public const string Version = "/v3";
    public const string CurrentPath = Root + Version;
}

/// <summary>Windows identity заполняет сервер Web по текущей сессии.</summary>
public sealed record DashboardSaveRequest(DashboardPage Page, string? Actor, string[]? ActorGroups);
