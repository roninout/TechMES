using Microsoft.AspNetCore.Mvc;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Param;

namespace TechMES.Web.Clients;

/// <summary>Читает и сохраняет Pages через текущий Active Runtime.</summary>
public sealed class DashboardApiClient(IHttpClientFactory clients, ParamApiClient paramApi)
{
    /// <summary>Получает каталог Pages через активный Runtime.</summary>
    public async Task<DashboardPageSummary[]> ListAsync(CancellationToken ct)
    {
        using var client = clients.CreateClient("RuntimeService");
        using var response = await client.GetAsync("api/dashboards", ct);
        return await ReadAsync<DashboardPageSummary[]>(response, ct);
    }

    /// <summary>Загружает полную конфигурацию выбранной страницы.</summary>
    public async Task<DashboardPage> GetAsync(Guid id, CancellationToken ct)
    {
        using var client = clients.CreateClient("RuntimeService");
        using var response = await client.GetAsync($"api/dashboards/{id:D}", ct);
        return await ReadAsync<DashboardPage>(response, ct);
    }

    /// <summary>Передаёт текущую ревизию страницы и Windows-учётную запись редактора.</summary>
    public async Task<DashboardPage> SaveAsync(DashboardPage page, CancellationToken ct)
    {
        var actor = new ParamWriteRequest();
        await paramApi.FillWriteActorAsync(actor);

        using var client = clients.CreateClient("RuntimeService");
        var request = new DashboardSaveRequest(page, actor.Actor, actor.ActorGroups?.ToArray());
        using var response = await client.PostAsJsonAsync("api/dashboards", request, ct);
        return await ReadAsync<DashboardPage>(response, ct);
    }

    /// <summary>Читает ответ Runtime и передаёт диагностическое сообщение в редактор при сбое.</summary>
    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var problem = response.Content.Headers.ContentType?.MediaType == "application/problem+json"
                ? await response.Content.ReadFromJsonAsync<ProblemDetails>(ct)
                : null;
            throw new HttpRequestException(problem?.Detail ?? $"Pages request failed (HTTP {(int)response.StatusCode}).",
                null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<T>(ct)
            ?? throw new InvalidDataException("Runtime returned an empty Pages response.");
    }
}
