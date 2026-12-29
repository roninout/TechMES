using System.Text.Json;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using TechMES.Application.Dashboards;
using TechMES.Contracts.Dashboards;
using TechMES.Infrastructure.PostgreSql.Connections;

namespace TechMES.Infrastructure.PostgreSql.Dashboards;

/// <summary>Сохраняет макет и настройки графиков целиком в MainDB.</summary>
public sealed class PostgreSqlDashboardPageStore(MainDatabaseFailover database, ILogger<PostgreSqlDashboardPageStore> logger) : IDashboardPageStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DashboardPageSummary>> ListAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, title
            FROM public.dashboard_page
            ORDER BY title, id;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);

        var pages = new List<DashboardPageSummary>();
        while (await reader.ReadAsync(ct))
            pages.Add(new DashboardPageSummary(reader.GetGuid(0), reader.GetString(1)));

        return pages;
    }

    /// <inheritdoc />
    public async Task<DashboardPage?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await database.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT revision, title, tiles, grid
            FROM public.dashboard_page
            WHERE id = @id;
            """, connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);

        if (!await reader.ReadAsync(ct))
            return null;

        var page = ReadPage(id, reader);
        LogPage("Read", page, connection);
        return page;
    }

    /// <inheritdoc />
    public async Task<DashboardPage?> SaveAsync(DashboardPage page, string actor, CancellationToken ct)
    {
        // Сравнение ревизии и сохранение выполняются одним SQL-оператором.
        const string create = """
            INSERT INTO public.dashboard_page (id, title, tiles, grid, updated_by)
            VALUES (@id, @title, @tiles, @grid, @actor)
            ON CONFLICT (id) DO NOTHING
            RETURNING revision, title, tiles, grid;
            """;
        const string update = """
            UPDATE public.dashboard_page
            SET revision = revision + 1, title = @title, tiles = @tiles, grid = @grid,
                updated_by = @actor, updated_at = now()
            WHERE id = @id AND revision = @revision
            RETURNING revision, title, tiles, grid;
            """;

        await using var connection = await database.OpenAsync(ct);
        await using var command = new NpgsqlCommand(page.Revision == 0 ? create : update, connection);
        command.Parameters.AddWithValue("id", page.Id);
        command.Parameters.AddWithValue("title", page.Title.Trim());
        command.Parameters.AddWithValue("tiles", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(page.Tiles, Json));
        command.Parameters.AddWithValue("grid", NpgsqlDbType.Jsonb,
            page.Grid == DashboardGridSettings.Legacy ? DBNull.Value : JsonSerializer.Serialize(page.Grid, Json));
        command.Parameters.AddWithValue("actor", actor);
        if (page.Revision != 0)
            command.Parameters.AddWithValue("revision", page.Revision);

        // RETURNING читает сохранённый JSONB, а не возвращает исходный объект запроса.
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        var saved = ReadPage(page.Id, reader);
        LogPage("Write", saved, connection);
        return saved;
    }

    /// <summary>Фиксирует источник MainDB и ревизию страницы без строки подключения или содержимого тегов.</summary>
    private void LogPage(string operation, DashboardPage page, NpgsqlConnection connection)
    {
        logger.LogInformation("Pages MainDB {Operation}: PageId={PageId}, Revision={Revision}, Server={Server}, Database={Database}.",
            operation, page.Id, page.Revision, connection.DataSource, connection.Database);
    }

    /// <summary>Восстанавливает страницу из полей PostgreSQL одинаково при GET и после записи.</summary>
    private static DashboardPage ReadPage(Guid id, NpgsqlDataReader reader)
    {
        var tiles = JsonSerializer.Deserialize<DashboardTile[]>(reader.GetString(2), Json)
            ?? throw new InvalidDataException("Dashboard tiles were not found in the saved page.");

        // Страницы, сохранённые до появления настройки сетки, хранят координаты ячеек 12 × 100.
        var grid = reader.IsDBNull(3)
            ? DashboardGridSettings.Legacy
            : JsonSerializer.Deserialize<DashboardGridSettings>(reader.GetString(3), Json);
        if (grid is null || !grid.IsValid())
            throw new InvalidDataException("The saved dashboard has invalid grid settings.");

        return new DashboardPage(id, reader.GetInt64(0), reader.GetString(1), tiles) { Grid = grid };
    }
}
