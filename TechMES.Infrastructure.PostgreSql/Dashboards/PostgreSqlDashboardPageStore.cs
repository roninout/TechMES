using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using TechMES.Application.Dashboards;
using TechMES.Contracts.Dashboards;
using TechMES.Infrastructure.PostgreSql.Connections;

namespace TechMES.Infrastructure.PostgreSql.Dashboards;

/// <summary>Сохраняет макет и настройки графиков целиком в MainDB.</summary>
public sealed class PostgreSqlDashboardPageStore(MainDatabaseFailover database) : IDashboardPageStore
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
            SELECT revision, title, tiles
            FROM public.dashboard_page
            WHERE id = @id;
            """, connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);

        if (!await reader.ReadAsync(ct))
            return null;

        var tiles = JsonSerializer.Deserialize<DashboardTile[]>(reader.GetString(2), Json)
            ?? throw new InvalidDataException("Dashboard tiles were not found in the saved page.");

        return new DashboardPage(id, reader.GetInt64(0), reader.GetString(1), tiles);
    }

    /// <inheritdoc />
    public async Task<DashboardPage?> SaveAsync(DashboardPage page, string actor, CancellationToken ct)
    {
        // Сравнение ревизии и сохранение выполняются одним SQL-оператором.
        const string create = """
            INSERT INTO public.dashboard_page (id, title, tiles, updated_by)
            VALUES (@id, @title, @tiles, @actor)
            ON CONFLICT (id) DO NOTHING
            RETURNING revision;
            """;
        const string update = """
            UPDATE public.dashboard_page
            SET revision = revision + 1, title = @title, tiles = @tiles,
                updated_by = @actor, updated_at = now()
            WHERE id = @id AND revision = @revision
            RETURNING revision;
            """;

        await using var connection = await database.OpenAsync(ct);
        await using var command = new NpgsqlCommand(page.Revision == 0 ? create : update, connection);
        command.Parameters.AddWithValue("id", page.Id);
        command.Parameters.AddWithValue("title", page.Title.Trim());
        command.Parameters.AddWithValue("tiles", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(page.Tiles, Json));
        command.Parameters.AddWithValue("actor", actor);
        if (page.Revision != 0)
            command.Parameters.AddWithValue("revision", page.Revision);

        return await command.ExecuteScalarAsync(ct) is long revision
            ? page with { Title = page.Title.Trim(), Revision = revision }
            : null;
    }
}
