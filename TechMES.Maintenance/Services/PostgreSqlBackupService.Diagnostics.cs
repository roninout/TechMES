using System.Diagnostics;
using System.IO;
using Npgsql;
using TechMES.Maintenance.ViewModels;

namespace TechMES.Maintenance.Services;

internal sealed partial class PostgreSqlBackupService
{
    public sealed record DatabaseDiagnostic(string Name, bool Ready, string Status);
    public sealed record Diagnostics(string Tools, string Folder, string Readiness, IReadOnlyList<DatabaseDiagnostic> Databases);

    public static async Task<Diagnostics> DiagnoseAsync(Settings settings, TypedAppSettingsViewModel runtime)
    {
        string tools;
        var ready = true;
        try
        {
            var path = FindBinaries(settings.Binaries);
            var versions = await Task.WhenAll(
                CheckToolAsync(Path.Combine(path, "pg_dump.exe")),
                CheckToolAsync(Path.Combine(path, "pg_restore.exe")));
            tools = string.Join(" · ", versions);
            if (string.IsNullOrWhiteSpace(settings.Binaries))
                tools = path + Environment.NewLine + tools;
        }
        catch (Exception ex)
        {
            ready = false;
            tools = ex.Message;
        }

        var checks = new List<string>();
        try
        {
            RequireAdministrator();
        }
        catch (InvalidOperationException ex)
        {
            ready = false;
            checks.Add(ex.Message);
        }

        string folderStatus;
        try
        {
            await Task.Run(() => CheckFolder(settings.Folder));
            folderStatus = "Папка доступна на запись для текущей учётной записи.";
        }
        catch (Exception ex)
        {
            ready = false;
            folderStatus = ex.Message;
        }

        DatabaseDiagnostic[] databases = [];
        if (settings.Databases.Length == 0)
        {
            checks.Add("Выберите базы для проверки подключения.");
            ready = false;
        }
        else
        {
            try
            {
                var endpoints = GetEndpoints(runtime);
                databases = await Task.WhenAll(settings.Databases.Select(database => CheckDatabaseAsync(database, endpoints)));
                ready &= databases.All(database => database.Ready);
            }
            catch (Exception ex)
            {
                ready = false;
                checks.Add(ex.Message);
            }
        }

        if (ready)
            checks.Add("Предварительные проверки пройдены.");

        return new Diagnostics(tools, folderStatus, string.Join(Environment.NewLine, checks), databases);
    }

    private static async Task<string> CheckToolAsync(string executable)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--version");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить " + executable);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill();
            throw new InvalidOperationException("Нет ответа от " + Path.GetFileName(executable));
        }

        var output = (await outputTask).Trim();
        var error = (await errorTask).Trim();
        if (process.ExitCode != 0 || output.Length == 0)
            throw new InvalidOperationException($"{Path.GetFileName(executable)} не запустилась (код {process.ExitCode}). {error}");
        if (!output.StartsWith($"{Path.GetFileNameWithoutExtension(executable)} (PostgreSQL) 18.", StringComparison.Ordinal))
            throw new InvalidOperationException($"Ожидается версия PostgreSQL 18. Найдена {output}.");

        return output;
    }

    private static void CheckFolder(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
            throw new InvalidOperationException("Укажите абсолютный путь к папке архивов.");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("Выберите существующую папку для проверки записи.");

        var probe = Path.Combine(folder, $".techmes-backup-{Guid.NewGuid():N}.tmp");
        using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        file.WriteByte(0);
    }

    private static async Task<DatabaseDiagnostic> CheckDatabaseAsync(string database, Endpoint[] endpoints)
    {
        var failures = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var address = $"{endpoint.Host}:{endpoint.Port}";
            var options = new NpgsqlConnectionStringBuilder
            {
                Host = endpoint.Host,
                Port = endpoint.Port,
                Database = database,
                Username = endpoint.Username,
                Password = endpoint.Password,
                SslMode = endpoint.SslMode,
                RootCertificate = endpoint.RootCertificate,
                Pooling = false,
                Timeout = 5,
                CommandTimeout = 5
            };

            try
            {
                await using var connection = new NpgsqlConnection(options.ConnectionString);
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand(
                    "SELECT NOT pg_is_in_recovery() AND current_setting('transaction_read_only') = 'off'", connection);
                if (await command.ExecuteScalarAsync() is true)
                    return new DatabaseDiagnostic(database, true, $"Подключение к активному узлу {address}.");

                failures.Add($"{address}: только чтение");
            }
            catch (NpgsqlException ex)
            {
                failures.Add($"{address}: {(ex is PostgresException server ? server.MessageText : ex.Message)}");
            }
            catch (TimeoutException)
            {
                failures.Add($"{address}: истекло время подключения");
            }
        }

        return new DatabaseDiagnostic(database, false, $"Активный узел недоступен. {string.Join(" · ", failures)}");
    }
}
