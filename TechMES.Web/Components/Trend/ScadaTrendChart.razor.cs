using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Radzen;
using Radzen.Blazor;
using TechMES.Contracts.Param;
using TechMES.Web.Clients;
using TechMES.Web.Settings;

namespace TechMES.Web.Components.Trend;

public partial class ScadaTrendChart : IAsyncDisposable
{
    private const int MaxSeries = 8, MaxStoredPoints = 90_001, RequestChunkMinutes = 60;
    private static readonly string[] Palette = ["var(--rz-primary)", "#00a65a", "#e69500", "#e91e63", "#9263d9", "#00a8b5", "#795548", "#607d8b"];

    [Inject] private ParamApiClient ParamApi { get; set; } = default!;
    [Inject] private IOptions<ParamUiOptions> ParamOptions { get; set; } = default!;

    [Parameter] public IReadOnlyList<ScadaTrendSeries> Series { get; set; } = [];
    [Parameter] public bool AutoScale { get; set; } = true;
    [Parameter] public bool ShowScaleToggle { get; set; }
    [Parameter] public double? Minimum { get; set; }
    [Parameter] public double? Maximum { get; set; }
    [Parameter] public bool ShowDataLabels { get; set; } = true;
    [Parameter] public int Height { get; set; } = 360;
    [Parameter] public int? VisibleWindowMinutes { get; set; }
    [Parameter] public int? HistoryWindowMinutes { get; set; }
    [Parameter] public bool IsDashboardTile { get; set; }
    [Parameter] public string DashboardNumberPattern { get; set; } = "0.##";
    [Parameter] public bool HideHistoryControls { get; set; }
    [Parameter] public bool HideTrendlines { get; set; }

    private bool ShowLiveButton => IsDashboardTile ? !_live : !HideHistoryControls;
    private bool ShowToolbar => !HideHistoryControls || !HideTrendlines || ShowScaleToggle || ShowLiveButton;

    private string ChartStyle => IsDashboardTile
        ? "position:absolute; inset:0; height:100%; width:100%;"
        : $"height:{Math.Clamp(Height, 160, 1200)}px; width:100%;";

    private readonly CancellationTokenSource _cts = new();
    private RadzenChart? _chart;
    private PeriodicTimer? _timer;
    private Task? _pollTask;
    private ScadaTrendSeries[] _configuration = [];
    private List<SeriesState> _series = [];

    private DateTime _selectedDate, _dayFromUtc, _dayToUtc, _toUtc;
    private CancellationTokenSource? _loadCancellation;
    private bool _loading => _loadCancellation is not null;
    private bool? _configuredAutoScale;
    private bool _disposed, _reloadChart, _live = true, _autoScale, _viewAdjusted;
    private int _version, _navigatorVersion, _windowMinutes;
    private double _viewStart, _viewEnd = 1;
    private double? _navigatorStart;

    private string _message = "", _configurationError = "", _analysisTag = "";
    private bool _showAnalysis, _linear, _polynomial, _movingAverage, _mean, _median, _mode;
    private int _order = 2, _period = 6;

    // Одинаковая общая шкала времени для всех серий графика и Navigator.
    private DateTime AxisFrom => TimeBounds.From;
    private DateTime AxisTo => TimeBounds.To;
    private bool CanNavigate => _series.SelectMany(s => s.Navigator).Select(p => p.Time).Distinct().Take(2).Count() > 1;
    private (DateTime From, DateTime To) TimeBounds
    {
        get
        {
            var loaded = _series.Where(s => s.History.Count > 0).ToArray();

            if (loaded.Length == 0)
                return (_dayFromUtc, _toUtc == default ? _dayToUtc : _toUtc);

            var from = loaded.Min(s => s.History[0].Time);
            var to = loaded.Max(s => s.History[^1].Time);

            if (from < to)
                return (from, to);

            // Для единственной временной точки даём шкале ненулевую ширину.
            return (from > _dayFromUtc ? from.AddSeconds(-1) : from, to.AddSeconds(1) < _dayToUtc ? to.AddSeconds(1) : _dayToUtc);
        }
    }
    private bool HasFixedScale => !_autoScale && Minimum.HasValue && Maximum.HasValue && double.IsFinite(Minimum.Value) && double.IsFinite(Maximum.Value) && Minimum.Value < Maximum.Value;

    /// <summary>Нормализует время точки архива, считая значения без смещения временем UTC.</summary>
    private static DateTime AsUtc(DateTime value) => value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();

    /// <summary>Показывает локальное время на основной оси X.</summary>
    private static string FormatAxisTime(object value) => value is DateTime time ? AsUtc(time).ToLocalTime().ToString("HH:mm") : "";

    /// <summary>Подписывает границы навигатора локальными датой и временем.</summary>
    private static string FormatNavigatorTime(object value) => value is DateTime time ? AsUtc(time).ToLocalTime().ToString("dd.MM HH:mm") : "";

    /// <summary>Форматирует значение пера с его единицей измерения.</summary>
    internal static string FormatPenValue(double number, string? unit, string format = "0.######")
    {
        var value = number.ToString(format, CultureInfo.InvariantCulture);
        unit = unit?.Trim() ?? "";
        if (unit.Length == 0)
            return value;

        return unit[0] is '%' or '°' ? value + unit : $"{value} {unit}";
    }

    /// <summary>Возвращает перья, включённые в легенде, в порядке настройки плитки.</summary>
    private IEnumerable<SeriesState> GetVisibleTooltipSeries()
    {
        var visible = _chart?.GetSeries()
            .Where(series => series.Visible)
            .OfType<CartesianSeries<TrendPoint>>()
            .Select(series => series.Data);

        return visible is null ? [] : _series.Where(series => visible.Any(data => ReferenceEquals(data, series.Points)));
    }

    /// <summary>Находит последний отсчёт к выбранному времени в пределах архива данного пера.</summary>
    private static TrendPoint? FindSampleAt(IReadOnlyList<TrendPoint> history, DateTime time)
    {
        if (history.Count == 0 || time < history[0].Time || time > history[^1].Time)
            return null;

        var first = 0;
        var last = history.Count - 1;
        while (first < last)
        {
            var middle = first + (last - first + 1) / 2;
            if (history[middle].Time <= time)
                first = middle;
            else
                last = middle - 1;
        }

        return history[first];
    }

    /// <summary>
    /// При создании графика берёт начальный режим шкалы из настроек вызывающей страницы.
    /// Param передаёт фиксированный режим, формулы сохраняют автоматический.
    /// </summary>
    protected override void OnInitialized()
    {
        _autoScale = AutoScale;
        _windowMinutes = HistoryWindowMinutes is int period ? Math.Clamp(period, 1, 1440)
            : Math.Clamp(VisibleWindowMinutes ?? ParamOptions.Value.TrendWindowMinutes, 1, 240);
        BeginDay(DateTime.Today);
    }

    /// <summary>Проверяет конфигурацию серий и перезагружает архив при её изменении.</summary>
    protected override async Task OnParametersSetAsync()
    {
        var configuration = Series.Select(s => s with { TagName = s.TagName.Trim() }).ToArray();

        _configurationError = configuration.Length > MaxSeries ? $"A chart supports up to {MaxSeries} series." :
            configuration.Any(s => s.TagName.Length == 0) ? "Every series requires a tag name." :
            configuration.Select(s => s.TagName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != configuration.Length ? "Series tag names must be unique." :
            configuration.Any(s => !Enum.IsDefined(s.Style) || !double.IsFinite(s.StrokeWidth) || s.StrokeWidth < 0.5 || s.StrokeWidth > 10) ? "Invalid series style or stroke width." : "";

        if (_configurationError.Length > 0)
        {
            CancelLoad();
            _version++;
            _configuration = [];
            _series = [];
            _live = false;
            return;
        }

        if (_configuredAutoScale != AutoScale)
        {
            _configuredAutoScale = AutoScale;
            _autoScale = AutoScale;
        }

        if (!_configuration.SequenceEqual(configuration))
        {
            // При выборе другого оборудования возвращаем начальный режим шкалы. Обычный циклический snapshot с теми же сериями режим не сбрасывает.
            _autoScale = AutoScale;
            _configuration = configuration;
            _series = configuration.Select((options, index) => new SeriesState(options, Palette[index])).ToList();
            _analysisTag = _series.FirstOrDefault()?.Tag ?? "";
            BeginDay(DateTime.Today);
            _live = true;
            await LoadAsync(reset: true);
        }

        if (_timer is null && !_disposed && _series.Count > 0)
        {
            _timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            _pollTask = PollAsync();
        }
    }

    /// <summary>Переводит границы выбранных локальных суток в UTC.</summary>
    private static (DateTime From, DateTime To) GetDayBounds(DateTime date, TimeZoneInfo zone)
    {
        var midnight = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        return (TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeZoneInfo.ConvertTimeToUtc(midnight.AddDays(1), zone));
    }

    /// <summary>Сбрасывает накопленные точки и диапазон при переходе на другую дату.</summary>
    private void BeginDay(DateTime date)
    {
        CancelLoad();
        _selectedDate = date.Date;
        (_dayFromUtc, _dayToUtc) = GetDayBounds(_selectedDate, TimeZoneInfo.Local);
        _version++;
        _toUtc = default;
        _message = "";
        _navigatorStart = null;
        _viewStart = 0;
        _viewEnd = 1;
        _viewAdjusted = false;

        foreach (var series in _series)
        {
            series.History = [];
            series.Points = [];
            series.Navigator = [];
            series.LastVisiblePoint = null;
            series.Message = series.Options.TrendAvailable == false ? "No trend is configured." : "";
            series.Supported = series.Options.TrendAvailable;
        }
    }

    /// <summary>Загружает историю выбранной даты, сохраняя Live для текущего дня.</summary>
    private async Task OnDateChangedAsync(DateTime? date)
    {
        if (_loading || _disposed || !date.HasValue || date.Value.Date > DateTime.Today) return;

        BeginDay(date.Value);
        _live = _selectedDate == DateTime.Today;
        await LoadAsync(reset: true);
    }

    /// <summary>Возвращает график к текущему времени и возобновляет чтение.</summary>
    private async Task GoLiveAsync()
    {
        if (_loading || _disposed) return;

        if (_selectedDate != DateTime.Today)
            BeginDay(DateTime.Today);

        _live = true;
        _viewAdjusted = false;
        await LoadAsync(reset: _toUtc == default);
    }

    /// <summary>Подгружает новые точки активного графика и обрабатывает переход через полночь.</summary>
    private async Task PollAsync()
    {
        try
        {
            while (await _timer!.WaitForNextTickAsync(_cts.Token))
            {
                await InvokeAsync(async () =>
                {
                    if (_disposed || _loading || !_live || _configurationError.Length > 0 || !_series.Any(s => s.Supported != false)) return;

                    if (_selectedDate != DateTime.Today)
                    {
                        if (HistoryWindowMinutes.HasValue)
                        {
                            _selectedDate = DateTime.Today;
                            (_dayFromUtc, _dayToUtc) = GetDayBounds(_selectedDate, TimeZoneInfo.Local);
                        }
                        else
                        {
                            BeginDay(DateTime.Today);
                        }
                    }

                    await LoadAsync(reset: _toUtc == default);

                    if (!_disposed)
                        StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
    }

    /// <summary>Читает историю порциями и публикует данные только для актуального диапазона.</summary>
    private async Task LoadAsync(bool reset = false)
    {
        if (_loading || _disposed || _configurationError.Length > 0 || _series.Count == 0) return;

        using var load = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _loadCancellation = load;
        var ct = load.Token;

        var version = _version;
        var newestFirst = reset && _live;
        var now = DateTime.UtcNow;
        var to = now < _dayToUtc ? now : _dayToUtc;
        var from = reset || _toUtc == default ? _dayFromUtc : _toUtc.AddSeconds(-5);

        var cutoff = _dayFromUtc;
        // Для плиток период ограничивает реально загружаемый архив, включая Live через полночь.
        if (HistoryWindowMinutes.HasValue)
        {
            to = RoundDown(to, TimeSpan.TicksPerSecond * 5);
            var periodEnd = _live ? to : _dayToUtc;
            cutoff = _live ? periodEnd.AddMinutes(-_windowMinutes) : LaterOf(periodEnd.AddMinutes(-_windowMinutes), _dayFromUtc);
            if (reset)
                from = cutoff;
        }

        if (from < cutoff)
            from = cutoff;

        var activeTag = "";

        try
        {
            if (from >= to) return;

            var route = new TagTrendRoute();
            var pending = _series.Select(series => new PendingSeries(series, reset, cutoff, to)).ToArray();
            var preview = false;
            var cursor = newestFirst ? to : from;

            while (newestFirst ? cursor > from : cursor < to)
            {
                var start = newestFirst ? cursor.AddMinutes(-RequestChunkMinutes) : cursor;
                var end = newestFirst ? cursor : cursor.AddMinutes(RequestChunkMinutes);
                if (HistoryWindowMinutes.HasValue)
                {
                    // Целые часы UTC дают двум плиткам общий архивный запрос.
                    if (newestFirst)
                        start = RoundDown(cursor.AddTicks(-1), TimeSpan.TicksPerHour);
                    else
                        end = RoundDown(cursor, TimeSpan.TicksPerHour).AddHours(1);
                }

                if (start < from) start = from;
                if (end > to) end = to;

                foreach (var item in pending.Where(item => item.Supported != false))
                {
                    activeTag = item.Series.Tag;
                    var response = await ParamApi.GetTagTrendAsync(activeTag, start, end, route, ct, shareRead: HistoryWindowMinutes.HasValue);
                    ct.ThrowIfCancellationRequested();
                    item.Supported = response.Supported;

                    if (!response.Supported)
                    {
                        item.Points.Clear();
                        continue;
                    }

                    foreach (var point in response.Points)
                    {
                        var time = AsUtc(point.Time);
                        if (!double.IsFinite(point.Value) || time < start || time > end || time >= _dayToUtc)
                            continue;

                        var sample = new TrendPoint { Time = time, Value = point.Value };
                        if (newestFirst)
                            item.Points.TryAdd(time, sample);
                        else
                            item.Points[time] = sample;

                        if (item.Points.Count > MaxStoredPoints)
                            throw new InvalidDataException();
                    }
                }

                cursor = newestFirst ? start : end;
                var hasMore = newestFirst ? cursor > from : cursor < to;

                // Показываем первую порцию с данными, сохраняя одинаковый диапазон у всех серий.
                if (reset && !preview && hasMore && pending.Any(item => item.Points.Count > 0))
                {
                    PublishHistory(pending);
                    preview = true;
                    StateHasChanged();
                }

                if (pending.All(item => item.Supported == false))
                    break;
            }

            _toUtc = to;
            PublishHistory(pending);
        }
        catch (Exception) when (_disposed || version != _version) { }
        catch (Exception error)
        {
            // Live на плитке повторяет чтение на следующем тике после временной перегрузки.
            if (!HistoryWindowMinutes.HasValue || error is InvalidDataException)
                _live = false;

            var reason = error is InvalidDataException ? "Too many trend samples." : error is OperationCanceledException ? "Trend request timed out." : "Trend data could not be loaded.";
            _message = $"{activeTag}: {reason} Select a date again or Live.";
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, load))
                _loadCancellation = null;
        }
    }

    /// <summary>Округляет UTC вниз до начала заданного интервала.</summary>
    private static DateTime RoundDown(DateTime utc, long ticks) => utc.AddTicks(-(utc.Ticks % ticks));

    /// <summary>Возвращает более позднюю границу диапазона.</summary>
    private static DateTime LaterOf(DateTime first, DateTime second) => first > second ? first : second;

    /// <summary>Применяет считанные порции, пересчитывает обзор и восстанавливает видимый диапазон.</summary>
    private void PublishHistory(PendingSeries[] pending)
    {
        var visible = VisibleRange();
        foreach (var item in pending)
        {
            var series = item.Series;
            series.Supported = item.Supported;
            series.History = item.Points.Values.OrderBy(point => point.Time).ToList();
            series.Navigator = ReducePoints(series.History, Math.Min(600, 1600 / _series.Count));
            series.Message = series.Supported == false ? "No trend is configured."
                : series.History.Count == 0 ? "No data for the selected day." : "";
        }

        _navigatorVersion++;
        if (_viewAdjusted)
            SetVisibleRange(visible.From, visible.To);
        else
            SetVisibleRange(_selectedDate == DateTime.Today ? AxisTo.AddMinutes(-_windowMinutes) : AxisFrom, AxisTo);
        RefreshChartPoints();
        _message = "";
    }

    /// <summary>Отменяет чтение архива для предыдущего диапазона.</summary>
    private void CancelLoad()
    {
        var load = _loadCancellation;
        _loadCancellation = null;
        load?.Cancel();
    }

    private enum OverlayHint
    {
        Linear,
        Polynomial,
        MovingAverage,
        Mean,
        Median,
        Mode,
        Order,
        Period,
        Series
    }

    private ElementReference _linearAnchor, _polynomialAnchor, _movingAverageAnchor, _meanAnchor, _medianAnchor, _modeAnchor;

    /// <summary>Переключает панель анализа и запрашивает перерисовку графика.</summary>
    private void ToggleAnalysis()
    {
        _showAnalysis = !_showAnalysis;
        _reloadChart = true;
    }

    /// <summary>
    /// Переключает только вертикальную шкалу. Данные, окно времени и Live не меняются.
    /// После рендера Radzen Chart пересчитывает ось из новых Min/Max.
    /// </summary>
    private void ToggleScale()
    {
        if (!ShowScaleToggle || !Minimum.HasValue || !Maximum.HasValue || !double.IsFinite(Minimum.Value) || !double.IsFinite(Maximum.Value) || Minimum.Value >= Maximum.Value)
            return;

        _autoScale = !_autoScale;
        _reloadChart = true;
    }

    /// <summary>Перерисовывает статистические линии после обновления их настроек.</summary>
    private void OnAnalysisChanged()
    {
        // Перерисовываем после регистрации/удаления overlays в новом дереве компонентов.
        // OnAfterRenderAsync вызывает Reload без повторного чтения SCADA и смены диапазона.
        _reloadChart = true;
    }

    /// <summary>Открывает пояснение для выбранного элемента панели анализа.</summary>
    private void ShowOverlayTooltip(ElementReference element, OverlayHint hint)
    {
        var text = hint switch
        {
            OverlayHint.Linear => "Fits a straight line to the displayed samples to show the overall direction of change.",
            OverlayHint.Polynomial => "Fits a polynomial curve to the displayed samples. The selected order controls the degree of the curve.",
            OverlayHint.MovingAverage => "Smooths the displayed samples using a rolling average. The period is a number of samples, not seconds.",
            OverlayHint.Mean => "Shows the arithmetic mean of the displayed sample values as a horizontal line.",
            OverlayHint.Median => "Shows the middle value of the sorted displayed samples as a horizontal line.",
            OverlayHint.Mode => "Shows the most frequent value among the displayed samples as a horizontal line.",
            OverlayHint.Order => "Polynomial degree, from 1 to 6. Requires more displayed samples than the selected degree.",
            OverlayHint.Period => "Moving average window, from 2 to 200 displayed samples. A larger window produces a smoother line.",
            OverlayHint.Series => "Selects the series used for all regression and statistical overlays.",
            _ => string.Empty
        };

        OverlayTooltips.Open(element, text, new TooltipOptions { Position = TooltipPosition.Bottom, Delay = 350, Duration = null, Style = "max-width:340px; white-space:normal;" });
    }

    /// <summary>Закрывает подсказку панели анализа.</summary>
    private void HideOverlayTooltip() => OverlayTooltips.Close();

    /// <summary>Приостанавливает обновление, пока пользователь просматривает выбранный диапазон.</summary>
    private void PauseLive()
    {
        _live = false;
        _viewAdjusted = true;
    }

    /// <summary>Запоминает левую границу навигатора до применения обеих границ.</summary>
    private void OnNavigatorStartChanged(double value)
    {
        _navigatorStart = value;
        PauseLive();
    }

    /// <summary>Применяет границы навигатора к главному графику.</summary>
    private void OnNavigatorEndChanged(double value)
    {
        OnViewChanged(new ChartViewChangeEventArgs { ViewStart = _navigatorStart ?? _viewStart, ViewEnd = value });
        _navigatorStart = null;
    }

    /// <summary>Обновляет видимый диапазон после масштабирования или навигации.</summary>
    private void OnViewChanged(ChartViewChangeEventArgs args)
    {
        if (Math.Abs(args.ViewStart - _viewStart) < 0.000001 && Math.Abs(args.ViewEnd - _viewEnd) < 0.000001) return;

        _viewStart = Math.Clamp(args.ViewStart, 0, 1);
        _viewEnd = Math.Clamp(args.ViewEnd, _viewStart, 1);
        PauseLive();

        RefreshChartPoints();
    }

    /// <summary>Переводит выбранные даты в нормализованные границы Radzen.</summary>
    private void SetVisibleRange(DateTime from, DateTime to)
    {
        var ticks = (AxisTo - AxisFrom).Ticks;

        if (ticks <= 0)
        {
            _viewStart = 0;
            _viewEnd = 1;
            return;
        }

        _viewStart = Math.Clamp((double)(from - AxisFrom).Ticks / ticks, 0, 1);
        _viewEnd = Math.Clamp((double)(to - AxisFrom).Ticks / ticks, _viewStart, 1);
    }

    /// <summary>Возвращает фактическое время начала и конца видимого диапазона.</summary>
    private (DateTime From, DateTime To) VisibleRange()
    {
        var (start, end) = TimeBounds;
        var ticks = (end - start).Ticks;
        return (start.AddTicks((long)(ticks * _viewStart)), start.AddTicks((long)(ticks * _viewEnd)));
    }

    /// <summary>Обновляет отображаемые точки и сохраняет соседние отсчёты на границах окна.</summary>
    private void RefreshChartPoints()
    {
        var (from, to) = VisibleRange();
        foreach (var series in _series)
        {
            var first = series.History.FindIndex(p => p.Time >= from);

            if (first < 0)
                first = series.History.Count;

            var end = first;

            while (end < series.History.Count && series.History[end].Time <= to)
                end++;

            series.LastVisiblePoint = end > first ? series.History[end - 1] : null;
            series.Points = ReducePoints(series.History.GetRange(first, end - first), Math.Min(1200, 4800 / _series.Count) - 2);

            if (first > 0)
                series.Points.Insert(0, series.History[first - 1]);

            if (end < series.History.Count)
                series.Points.Add(series.History[end]);
        }

        _reloadChart = true;
    }

    /// <summary>Уменьшает выборку с сохранением крайних точек и локальных экстремумов.</summary>
    private static List<TrendPoint> ReducePoints(List<TrendPoint> source, int limit)
    {
        if (source.Count <= limit)
            return source.ToList();

        var result = new List<TrendPoint>(limit) { source[0] };
        var buckets = (limit - 2) / 2;
        var innerCount = source.Count - 2;

        for (var bucket = 0; bucket < buckets; bucket++)
        {
            var start = 1 + (int)((long)bucket * innerCount / buckets);
            var end = 1 + (int)((long)(bucket + 1) * innerCount / buckets);
            var min = start;
            var max = start;

            for (var index = start + 1; index < end; index++)
            {
                if (source[index].Value < source[min].Value)
                    min = index;

                if (source[index].Value > source[max].Value)
                    max = index;
            }

            result.Add(source[Math.Min(min, max)]);

            if (min != max)
                result.Add(source[Math.Max(min, max)]);
        }

        result.Add(source[^1]);
        return result;
    }

    /// <summary>Перерисовывает Radzen Chart после обновления дерева серий.</summary>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_reloadChart && _chart is not null && !_disposed)
        {
            _reloadChart = false;
            await _chart.Reload();
        }
    }

    /// <summary>Останавливает таймер и завершает фоновые операции графика.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _cts.Cancel();
        _timer?.Dispose();

        if (_pollTask is not null)
            await _pollTask;

        _cts.Dispose();
    }

    public sealed class TrendPoint
    {
        public DateTime Time { get; set; }
        public double Value { get; set; }
    }

    private sealed class SeriesState(ScadaTrendSeries options, string fallbackColor)
    {
        public ScadaTrendSeries Options { get; } = options;
        public string Tag => Options.TagName;
        public string Name => string.IsNullOrWhiteSpace(Options.Title) ? Tag : Options.Title;
        public string Color => string.IsNullOrWhiteSpace(Options.Color) ? fallbackColor : Options.Color;
        public bool? Supported { get; set; } = options.TrendAvailable;
        public string Message { get; set; } = "";
        public List<TrendPoint> History { get; set; } = [];
        public List<TrendPoint> Points { get; set; } = [];
        public List<TrendPoint> Navigator { get; set; } = [];
        public TrendPoint? LastVisiblePoint { get; set; }
    }

    private sealed class PendingSeries(SeriesState series, bool reset, DateTime cutoff, DateTime to)
    {
        public SeriesState Series { get; } = series;
        public bool? Supported { get; set; } = reset ? series.Options.TrendAvailable : series.Supported;
        public Dictionary<DateTime, TrendPoint> Points { get; } = reset
            ? []
            : series.History.Where(point => point.Time >= cutoff && point.Time <= to).ToDictionary(point => point.Time);
    }
}
