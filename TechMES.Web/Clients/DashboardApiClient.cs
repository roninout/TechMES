using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using TechMES.Contracts.Dashboards;
using TechMES.Contracts.Param;

namespace TechMES.Web.Clients;

/// <summary>Читает и сохраняет Pages через текущий Active Runtime.</summary>
public sealed class DashboardApiClient(IHttpClientFactory clients, ParamApiClient paramApi, ILogger<DashboardApiClient> logger)
{
    /// <summary>Получает каталог Pages через активный Runtime.</summary>
    public async Task<DashboardPageSummary[]> ListAsync(CancellationToken ct)
    {
        using var client = clients.CreateClient("RuntimeService");
        using var response = await client.GetAsync(DashboardApiContract.CurrentPath, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw OutdatedRuntime();
        return await ReadAsync<DashboardPageSummary[]>(response, ct);
    }

    /// <summary>Загружает полную конфигурацию выбранной страницы.</summary>
    public async Task<DashboardPage> GetAsync(Guid id, CancellationToken ct)
    {
        using var client = clients.CreateClient("RuntimeService");
        using var response = await client.GetAsync($"{DashboardApiContract.CurrentPath}/{id:D}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidDataException("The page was not found, or the active Runtime uses an older Pages contract. Check the page and both Runtime versions.");
        var page = await ReadAsync<DashboardPage>(response, ct);
        LogPage("Read", page, response);
        return page;
    }

    /// <summary>Передаёт текущую ревизию страницы и Windows-учётную запись редактора.</summary>
    public async Task<DashboardPage> SaveAsync(DashboardPage page, CancellationToken ct)
    {
        var actor = new ParamWriteRequest();
        await paramApi.FillWriteActorAsync(actor);

        using var client = clients.CreateClient("RuntimeService");
        var request = new DashboardSaveRequest(page, actor.Actor, actor.ActorGroups?.ToArray());
        // Новая версия маршрута защищает от записи в Runtime со старым контрактом, включая резервный узел.
        using var response = await client.PostAsJsonAsync(DashboardApiContract.CurrentPath, request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw OutdatedRuntime();

        var saved = await ReadAsync<DashboardPage>(response, ct);
        VerifySavedPage(page, saved);
        LogPage("Write", saved, response);
        return saved;
    }

    /// <summary>Явно сообщает о несовместимой версии раньше, чем старый Runtime сможет отбросить новые поля.</summary>
    private static InvalidDataException OutdatedRuntime() =>
        new("Runtime Service uses an older Pages contract. Update Web and both Runtime nodes before opening or saving Pages.");

    /// <summary>Позволяет сравнить ID, ревизию и фактический адрес Runtime до и после обновления Web.</summary>
    private void LogPage(string operation, DashboardPage page, HttpResponseMessage response)
    {
        logger.LogInformation("Pages {Operation}: PageId={PageId}, Revision={Revision}, Runtime={Runtime}.",
            operation, page.Id, page.Revision, response.RequestMessage?.RequestUri?.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>Проверяет всю конфигурацию плиток и сетки, возвращённую из MainDB, исключая новую ревизию.</summary>
    private static void VerifySavedPage(DashboardPage expected, DashboardPage saved)
    {
        // JSONB может изменить порядок ключей словаря настроек; сравниваем содержимое, а не порядок свойств.
        if (saved.Id != expected.Id || saved.Title != expected.Title.Trim() || saved.Grid != expected.Grid ||
            saved.Revision <= expected.Revision ||
            !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(saved.Tiles), JsonSerializer.SerializeToElement(expected.Tiles)))
        {
            throw new InvalidDataException("MainDB returned different chart settings. Reopen the page and check Runtime versions before saving again.");
        }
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
