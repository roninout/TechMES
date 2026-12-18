using TechMES.Contracts.Dashboards;

namespace TechMES.Application.Dashboards;

public interface IDashboardPageStore
{
    /// <summary>Возвращает заголовки сохранённых страниц для списка выбора.</summary>
    Task<IReadOnlyList<DashboardPageSummary>> ListAsync(CancellationToken ct);

    /// <summary>Читает страницу вместе с плитками и текущей ревизией.</summary>
    Task<DashboardPage?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Сохраняет страницу целиком и возвращает новую ревизию или null при конфликте.</summary>
    Task<DashboardPage?> SaveAsync(DashboardPage page, string actor, CancellationToken ct);
}
