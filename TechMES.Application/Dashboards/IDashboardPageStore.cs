using TechMES.Contracts.Dashboards;

namespace TechMES.Application.Dashboards;

public interface IDashboardPageStore
{
    Task<IReadOnlyList<DashboardPageSummary>> ListAsync(CancellationToken ct);
    Task<DashboardPage?> GetAsync(Guid id, CancellationToken ct);
    Task<DashboardPage?> SaveAsync(DashboardPage page, string actor, CancellationToken ct);
}
