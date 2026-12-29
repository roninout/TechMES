using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Radzen;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Security;
using TechMES.Web.Clients;
using TechMES.Web.Components.Dashboards;
using TechMES.Web.State;

namespace TechMES.Web.Components.Pages;

public partial class Dashboards : IDisposable
{
    [Inject] private DashboardApiClient Api { get; set; } = default!;
    [Inject] private MenuNavigation Navigation { get; set; } = default!;
    [Inject] private DialogService Dialogs { get; set; } = default!;
    [Inject] private CurrentUserRoles Roles { get; set; } = default!;
    [Inject] private UserStateContext UserState { get; set; } = default!;
    [Inject] private IOptions<DashboardGridSettings> GridSettings { get; set; } = default!;

    [Parameter] public Guid? Id { get; set; }

    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _load;
    private DashboardPageSummary[] _catalog = [];
    private DashboardPage? _page;
    private DashboardPage? _draft;
    private DashboardGrid? _grid;
    private string _title = "";
    private string? _error;
    private bool _busy;
    private bool _showGrid;
    private bool _sidebarOpen;
    private bool CanEdit => Roles.HasRole(AppRoles.Engineer) || Roles.HasRole(AppRoles.Developer);
    private string PageHeading => _draft is null
        ? _page?.Title ?? "Pages"
        : string.IsNullOrWhiteSpace(_title) ? "New page" : _title.Trim();

    /// <summary>Обновляет каталог и открытую страницу при смене адреса.</summary>
    protected override async Task OnParametersSetAsync()
    {
        _load?.Cancel();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _load = load;
        _draft = null;
        _page = null;
        _error = null;
        _busy = true;

        try
        {
            await Roles.EnsureLoadedAsync();
            await UserState.EnsureLoadedAsync();
            var catalog = await Api.ListAsync(load.Token);
            load.Token.ThrowIfCancellationRequested();

            _catalog = catalog;
            if (Id is Guid id)
            {
                var page = await Api.GetAsync(id, load.Token);
                load.Token.ThrowIfCancellationRequested();
                _page = UseConfiguredGrid(page);
                UserState.Update(new { LastDashboardPageId = id });
                _sidebarOpen = false;
            }
            else if (UserState.Value.LastDashboardPageId is Guid remembered && catalog.Any(item => item.Id == remembered))
            {
                Navigation.NavigateTo($"/pages/{remembered:D}", replace: true);
            }
            else
            {
                UserState.Update(new { LastDashboardPageId = (Guid?)null });
                _sidebarOpen = true;
            }
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            // При переходе запрос предыдущей страницы больше не нужен.
        }
        catch (Exception error) when (IsRequestError(error) && !load.IsCancellationRequested)
        {
            _error = error.Message;
            _sidebarOpen = true;
        }
        finally
        {
            if (ReferenceEquals(_load, load))
            {
                _busy = false;
                _load = null;
            }
        }
    }

    /// <summary>Переносит макет на настроенный шаг, если все границы совпадают с ячейками новой сетки.</summary>
    private DashboardPage UseConfiguredGrid(DashboardPage page)
    {
        var source = page.Grid;
        var target = GridSettings.Value;
        if (source == target)
            return page;

        var tiles = new DashboardTile[page.Tiles.Length];
        for (var i = 0; i < tiles.Length; i++)
        {
            var tile = page.Tiles[i];
            var (x, xRemainder) = Math.DivRem(tile.X * target.Columns, source.Columns);
            var (width, widthRemainder) = Math.DivRem(tile.Width * target.Columns, source.Columns);
            var (y, yRemainder) = Math.DivRem(tile.Y * source.CellHeight, target.CellHeight);
            var (height, heightRemainder) = Math.DivRem(tile.Height * source.CellHeight, target.CellHeight);

            // При крупном шаге сохраняем исходную сетку, если иначе пришлось бы округлять координаты.
            if (xRemainder != 0 || widthRemainder != 0 || yRemainder != 0 || heightRemainder != 0 ||
                width < DashboardTile.MinimumWidth || height < DashboardTile.MinimumHeight)
                return page;

            tiles[i] = tile with { X = x, Y = y, Width = width, Height = height };
        }

        return page with { Grid = target, Tiles = tiles };
    }

    /// <summary>Открывает выбранную страницу или сбрасывает сохранённый выбор при очистке списка.</summary>
    private void SelectPage(Guid? pageId)
    {
        if (_busy || _draft is not null)
            return;

        if (pageId is null)
            UserState.Update(new { LastDashboardPageId = (Guid?)null });

        Navigation.NavigateTo(pageId is Guid id ? $"/pages/{id:D}" : "/pages");
    }

    /// <summary>Переключает видимость боковой панели Pages.</summary>
    private void ToggleSidebar() => _sidebarOpen = !_sidebarOpen;

    /// <summary>Начинает редактирование новой страницы с пустой сеткой.</summary>
    private void Create()
    {
        _draft = new DashboardPage(Guid.NewGuid(), 0, "", []) { Grid = GridSettings.Value };
        _sidebarOpen = false;
        _title = "";
        _error = null;
    }

    /// <summary>Создаёт черновик из текущей сохранённой страницы.</summary>
    private void BeginEdit()
    {
        _draft = _page;
        _sidebarOpen = false;
        _title = _page?.Title ?? "";
        _error = null;
    }

    /// <summary>Закрывает черновик и возвращает страницу в режим просмотра.</summary>
    private void CancelEdit()
    {
        _draft = null;
        _sidebarOpen = _page is null;
        _error = null;
    }

    /// <summary>Находит свободное место на сетке и открывает настройки новой плитки.</summary>
    private async Task AddChartAsync()
    {
        await EditLayoutAsync(async draft =>
        {
            if (draft.Tiles.Length >= DashboardPage.MaxTiles)
            {
                _error = $"This page already has {DashboardPage.MaxTiles} charts.";
                return draft;
            }

            const int width = 6, height = 4;
            // Сначала ищем свободное место рядом с существующими плитками.
            for (var y = 0; y <= draft.Grid.Rows - height; y++)
            {
                for (var x = 0; x <= draft.Grid.Columns - width; x++)
                {
                    if (draft.Tiles.Any(tile => x < tile.X + tile.Width && x + width > tile.X &&
                                               y < tile.Y + tile.Height && y + height > tile.Y))
                    {
                        continue;
                    }

                    var tile = new DashboardTile(Guid.NewGuid(), "", x, y, width, height,
                        new DashboardTrend(60, true, null, null, [new DashboardPen("", "", "#4076ed", false)]));
                    var added = await OpenChartAsync(tile);
                    return added is null ? draft : draft with { Tiles = [..draft.Tiles, added] };
                }
            }

            _error = "There is no free space for another chart.";
            return draft;
        });
    }

    /// <summary>Обновляет настройки выбранной плитки после подтверждения диалога.</summary>
    private async Task EditChartAsync(DashboardTile tile)
    {
        await EditLayoutAsync(async draft =>
        {
            var updated = await OpenChartAsync(draft.Tiles.Single(item => item.Id == tile.Id));
            return updated is null
                ? draft
                : draft with { Tiles = draft.Tiles.Select(item => item.Id == updated.Id ? updated : item).ToArray() };
        });
    }

    /// <summary>Удаляет плитку из черновика страницы.</summary>
    private Task RemoveChartAsync(Guid id) =>
        EditLayoutAsync(draft => Task.FromResult(draft with { Tiles = draft.Tiles.Where(tile => tile.Id != id).ToArray() }));

    /// <summary>Открывает настройки плитки и возвращает подтверждённый результат.</summary>
    private async Task<DashboardTile?> OpenChartAsync(DashboardTile tile)
    {
        var result = await Dialogs.OpenAsync<DashboardChartDialog>("Chart settings",
            new Dictionary<string, object?> { [nameof(DashboardChartDialog.Tile)] = tile },
            new DialogOptions { Width = "min(960px, 96vw)" });
        return result as DashboardTile;
    }

    /// <summary>Считывает позиции плиток из браузера перед изменением черновика.</summary>
    private async Task EditLayoutAsync(Func<DashboardPage, Task<DashboardPage>> edit)
    {
        if (_busy || !CanEdit || _draft is not { } draft)
            return;

        _busy = true;
        _error = null;
        try
        {
            if (_grid is not null)
                draft = draft with { Tiles = await _grid.ReadLayoutAsync(draft.Tiles) };

            var updated = await edit(draft);
            if (!_lifetime.IsCancellationRequested && _draft?.Id == draft.Id)
                _draft = updated;
        }
        catch (JSException)
        {
            _error = "The chart layout could not be read. Reload Pages and try again.";
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Проверяет и сохраняет страницу, затем открывает её сохранённую версию.</summary>
    private Task SaveAsync() => EditLayoutAsync(async draft =>
    {
        var pending = draft with { Title = _title.Trim() };
        if (DashboardPageValidation.Validate(pending) is { } error)
        {
            _error = error;
            return pending;
        }

        try
        {
            var saved = await Api.SaveAsync(pending, _lifetime.Token);
            if (_draft?.Id != draft.Id)
                return pending;

            _catalog = [.._catalog.Where(item => item.Id != saved.Id), new(saved.Id, saved.Title)];
            _catalog = _catalog.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
            _page = saved;
            _draft = null;

            if (Id != saved.Id)
                Navigation.NavigateTo($"/pages/{saved.Id:D}");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Страница уже закрыта.
        }
        catch (Exception exception) when (IsRequestError(exception))
        {
            _error = exception.Message;
        }

        return pending;
    });

    /// <summary>Определяет ошибки связи и данных, которые редактор показывает пользователю.</summary>
    private static bool IsRequestError(Exception error) =>
        error is HttpRequestException or JsonException or InvalidDataException or OperationCanceledException;

    /// <summary>Отменяет незавершённые запросы при уходе со страницы.</summary>
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
