using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Npgsql;
using TechMES.Maintenance.ViewModels;

namespace TechMES.Maintenance.Services;

internal sealed class PostgreSqlBackupService
{
    private const string ScriptName = "Backup-TechMESPostgreSql.ps1";
    private static string Storage => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TechMES.PostgreSqlBackup");
    private static string PlanPath => Path.Combine(Storage, "backup.json");
    public static string LastRunPath => Path.Combine(Storage, "last-run.log");

    public sealed record Settings(bool Enabled, string Folder, string Time, string[] Databases);
    public sealed record Archive(string Name, DateTime LastWriteTime, double SizeMb);

    public static Settings? Load()
    {
        if (!Directory.Exists(Storage))
            return null;

        EnsurePrivateStorage();
        return File.Exists(PlanPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(PlanPath)) : null;
    }

    public static string[] ConfiguredDatabases(TypedAppSettingsViewModel runtime)
    {
        var main = string.IsNullOrWhiteSpace(runtime.RuntimeDatabaseConnectionString)
            ? null
            : ParseConnection(runtime.RuntimeDatabaseConnectionString).Database;

        return new[] { main, runtime.RuntimeRecipesDatabase, runtime.RuntimeEventDatabase }
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<Archive> ListArchives(string folder, string database)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return [];

        var directory = new DirectoryInfo(Path.Combine(folder, DatabaseDirectory(database)));
        if (!directory.Exists)
            return [];

        return directory.EnumerateFiles("*.tar")
            .Where(file => DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .OrderByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => new Archive(file.Name, file.LastWriteTime, file.Length / (1024d * 1024d)))
            .ToArray();
    }

    public static async Task SaveAsync(Settings settings, TypedAppSettingsViewModel runtime)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Запустите Maintenance от имени администратора для настройки задания.");

        if (!TimeOnly.TryParseExact(settings.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidOperationException("Укажите время в формате ЧЧ:ММ.");

        if (settings.Enabled && (settings.Databases.Length == 0 || !Path.IsPathFullyQualified(settings.Folder)))
            throw new InvalidOperationException("Укажите абсолютный путь к папке и выберите хотя бы одну базу.");

        if (settings.Folder.Length > 0)
        {
            if (!Path.IsPathFullyQualified(settings.Folder))
                throw new InvalidOperationException("Укажите абсолютный путь к папке.");
            settings = settings with { Folder = Path.GetFullPath(settings.Folder) };
        }

        var endpoints = settings.Enabled ? GetEndpoints(runtime) : [];
        var binaries = settings.Enabled ? FindBinaries() : "";

        EnsurePrivateStorage();
        using var saveLock = new FileStream(Path.Combine(Storage, "save.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var packagedScript = Path.Combine(AppContext.BaseDirectory, "Tools", ScriptName);
        var installedScript = Path.Combine(Storage, ScriptName);
        var scriptCopy = Path.Combine(Storage, Guid.NewGuid().ToString("N") + ".ps1");

        try
        {
            File.Copy(packagedScript, scriptCopy);
            File.Move(scriptCopy, installedScript, true);
        }
        finally
        {
            File.Delete(scriptCopy);
        }

        var plan = JsonSerializer.Serialize(new
        {
            settings.Enabled,
            settings.Folder,
            settings.Time,
            settings.Databases,
            Binaries = binaries,
            Entries = settings.Databases.Select(name => new { Name = name, Directory = DatabaseDirectory(name) }).ToArray(),
            Endpoints = endpoints.Select(endpoint => new
            {
                endpoint.Host, endpoint.Port, endpoint.Username, endpoint.SslMode, endpoint.RootCertificate
            }).ToArray(),
            Passfile = string.Join("\n", endpoints.Where(endpoint => endpoint.Password.Length != 0).Select(endpoint =>
                string.Join(":", EscapePassfile(endpoint.Host), endpoint.Port.ToString(CultureInfo.InvariantCulture), "*",
                    EscapePassfile(endpoint.Username), EscapePassfile(endpoint.Password))))
        });

        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Storage,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", installedScript, "-Register" })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить Windows PowerShell.");
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(plan);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        var error = (await errorTask).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(error.Length > 0 ? error : "Windows Task Scheduler не сохранил задание.");
    }

    private sealed record Endpoint(string Host, int Port, string Username, string Password, string SslMode, string? RootCertificate);

    private static Endpoint[] GetEndpoints(TypedAppSettingsViewModel runtime)
    {
        if (string.IsNullOrWhiteSpace(runtime.RuntimeDatabaseConnectionString))
            throw new InvalidOperationException("Сначала настройте Main DB Primary в Runtime Appsettings.");

        var primary = ParseConnection(runtime.RuntimeDatabaseConnectionString);
        var optionalSecondary = runtime.RuntimeDatabaseConnectionStringSecondary;
        var connections = string.IsNullOrWhiteSpace(optionalSecondary) ? [primary] : new[] { primary, ParseConnection(optionalSecondary) };
        if (connections.Any(connection => string.IsNullOrWhiteSpace(connection.Host) ||
            string.IsNullOrWhiteSpace(connection.Username) || connection.Username == "*"))
            throw new InvalidOperationException("Укажите Host и Username в строках подключения Main DB.");

        var endpoints = connections.SelectMany(connection => connection.Host!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(hostName => new Endpoint(hostName, connection.Port, connection.Username!, connection.Password ?? "",
                    connection.SslMode switch
                    {
                        SslMode.VerifyCA => "verify-ca",
                        SslMode.VerifyFull => "verify-full",
                        _ => connection.SslMode.ToString().ToLowerInvariant()
                    }, connection.RootCertificate)))
            .Distinct()
            .ToArray();
        if (endpoints.Length == 0 || endpoints.Any(endpoint => endpoint.Host == "*"))
            throw new InvalidOperationException("Укажите конкретные адреса серверов Main DB.");
        return endpoints;
    }

    private static string FindBinaries()
    {
        static bool HasTools(string folder) => Path.IsPathFullyQualified(folder)
            && File.Exists(Path.Combine(folder, "pg_dump.exe"))
            && File.Exists(Path.Combine(folder, "pg_restore.exe"));

        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL", "18", "bin");
        if (HasTools(standard))
            return standard;

        using var installation = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PostgreSQL\Installations\postgresql-x64-18");
        if (installation?.GetValue("Base Directory") is string baseDirectory)
        {
            var registeredPath = Path.Combine(baseDirectory, "bin");
            if (HasTools(registeredPath))
                return registeredPath;
        }

        throw new InvalidOperationException("Установите клиентские утилиты pg_dump и pg_restore PostgreSQL 18 на компьютере планировщика.");
    }

    private static NpgsqlConnectionStringBuilder ParseConnection(string connectionString)
    {
        try { return new NpgsqlConnectionStringBuilder(connectionString); }
        catch (ArgumentException) { throw new InvalidOperationException("Проверьте формат строки подключения Main DB."); }
    }

    private static string DatabaseDirectory(string database)
    {
        var prefix = new string(database.Take(45).Select(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' ? character : '_').ToArray());
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(database)))[..16].ToLowerInvariant();
        return prefix + "-" + hash;
    }

    private static string EscapePassfile(string value)
    {
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new InvalidOperationException("Строка подключения содержит значение, которое нельзя безопасно записать в pgpass.");

        return value.Replace("\\", "\\\\").Replace(":", "\\:");
    }

    private static void EnsurePrivateStorage()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var directory = new DirectoryInfo(Storage);
        if (!directory.Exists)
        {
            var security = new DirectorySecurity();
            security.SetOwner(administrators);
            security.SetAccessRuleProtection(true, false);
            foreach (var principal in new[] { administrators, system })
                security.AddAccessRule(new FileSystemAccessRule(principal, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            directory.Create(security);
        }

        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Каталог задания PostgreSQL Backup не может быть ссылкой.");

        var current = directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        var owner = current.GetOwner(typeof(SecurityIdentifier));
        var rules = current.GetAccessRules(true, true, typeof(SecurityIdentifier));
        if ((!administrators.Equals(owner) && !system.Equals(owner)) || !current.AreAccessRulesProtected ||
            rules.Cast<FileSystemAccessRule>().Any(rule => rule.AccessControlType == AccessControlType.Allow &&
                !administrators.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference)))
        {
            throw new InvalidOperationException("Права каталога задания PostgreSQL Backup не соответствуют ожидаемым.");
        }
    }
}
