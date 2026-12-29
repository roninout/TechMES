using Microsoft.Extensions.Options;
using TechMES.Application.Dashboards;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Security;
using TechMES.Infrastructure.PostgreSql.Connections;
using TechMES.Runtime.Service.Runtime;

namespace TechMES.Runtime.Service.Endpoints;

public static class DashboardEndpoints
{
    /// <summary>Регистрирует маршруты чтения и сохранения Pages.</summary>
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/" + DashboardApiContract.Root);
        // Старые маршруты чтения можно оставить для диагностики и просмотра.
        group.MapGet("", ListAsync);
        group.MapGet("/{id:guid}", GetAsync);
        // Старый Web не должен перезаписывать новые поля конфигурацией устаревшего контракта.
        group.MapPost("", RejectLegacySave);
        group.MapPost("/v2", RejectLegacySave);
        group.MapGet(DashboardApiContract.Version, ListAsync);
        group.MapGet(DashboardApiContract.Version + "/{id:guid}", GetAsync);
        group.MapPost(DashboardApiContract.Version, SaveAsync);
    }

    /// <summary>Отклоняет сохранение из старого Web, чтобы не потерять настройки новых графиков.</summary>
    private static IResult RejectLegacySave() =>
        Results.Problem("Update TechMES Web and Runtime Service to the same version before saving Pages.", statusCode: 409);

    /// <summary>Возвращает заголовки страниц из MainDB.</summary>
    private static Task<IResult> ListAsync(IDashboardPageStore store, ILoggerFactory logger, CancellationToken ct) =>
        RunAsync(async () => Results.Ok(await store.ListAsync(ct)), logger, ct);

    /// <summary>Возвращает сохранённую страницу или HTTP 404.</summary>
    private static Task<IResult> GetAsync(Guid id, IDashboardPageStore store, ILoggerFactory logger, CancellationToken ct) =>
        RunAsync(async () => await store.GetAsync(id, ct) is { } page ? Results.Ok(page) : Results.NotFound(), logger, ct);

    /// <summary>Проверяет роль и настройки страницы перед записью с контролем ревизии.</summary>
    private static Task<IResult> SaveAsync(
        DashboardSaveRequest request, IDashboardPageStore store, IOptionsMonitor<RoleGroupOptions> roles,
        ILoggerFactory logger, CancellationToken ct)
    {
        var actorRoles = roles.CurrentValue.Resolve(request.ActorGroups ?? []);
        if (string.IsNullOrWhiteSpace(request.Actor) ||
            (!actorRoles.Contains(AppRoles.Engineer) && !actorRoles.Contains(AppRoles.Developer)))
        {
            return Task.FromResult(Results.Problem("Editing Pages requires the Engineer or Developer role.", statusCode: 403));
        }

        if (DashboardPageValidation.Validate(request.Page) is { } error)
            return Task.FromResult(Results.Problem(error, statusCode: 400));

        return RunAsync(async () => await store.SaveAsync(request.Page, request.Actor, ct) is { } saved
            ? Results.Ok(saved)
            : Results.Problem("The page changed in another session. Reopen it before saving.", statusCode: 409), logger, ct);
    }

    /// <summary>Логирует ошибки MainDB и сохраняет штатную обработку отмены и переключения Runtime.</summary>
    private static async Task<IResult> RunAsync(Func<Task<IResult>> operation, ILoggerFactory logger, CancellationToken ct)
    {
        try
        {
            return await operation();
        }
        catch (Exception error) when (error is not (MainDatabaseWriteBlockedException or RuntimeNotActiveException)
            && (error is not OperationCanceledException || !ct.IsCancellationRequested))
        {
            logger.CreateLogger(nameof(DashboardEndpoints)).LogError(error, "Dashboard MainDB request failed.");
            return Results.Problem("Pages database request failed. Check MainDB and the Runtime log.", statusCode: 503);
        }
    }
}
