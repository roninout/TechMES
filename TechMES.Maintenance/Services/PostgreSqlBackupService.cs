using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Npgsql;
using TechMES.Maintenance.ViewModels;

namespace TechMES.Maintenance.Services;

internal sealed partial class PostgreSqlBackupService
{
    private const string ScriptName = "Backup-TechMESPostgreSql.ps1";
    public const int DefaultArchiveLimit = 10;

    private static readonly string[] LegacyArchiveFormats = ["yyyy-MM-dd", "yyyy-MM-dd_HH-mm-ss-fff"];
    private static readonly string[] NamedArchiveFormats = ["yyyy-MM-dd", "yyyy-MM-dd_HH-mm-ss", "yyyy-MM-dd_HH-mm-ss-fff"];
    private static string Storage => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TechMES.PostgreSqlBackup");
    private static string PlanPath => Path.Combine(Storage, "backup.json");
    public static string LastRunPath => Path.Combine(Storage, "last-run.log");

    public enum ScheduleFrequency { Daily, Weekly, Monthly }

    public sealed record Settings(bool Enabled, string Folder, string Time, string[] Databases, string? Binaries = null,
        [property: JsonConverter(typeof(JsonStringEnumConverter<ScheduleFrequency>))] ScheduleFrequency Frequency = ScheduleFrequency.Daily,
        int ArchiveLimit = DefaultArchiveLimit);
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
        if (!Path.IsPathFullyQualified(folder))
            return [];

        var legacyDirectory = LegacyDatabaseDirectory(database);
        var archivePrefix = FileSystemDatabaseName(database, legacyDirectory);

        return new[] { archivePrefix, legacyDirectory }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(directory => new DirectoryInfo(Path.Combine(folder, directory)))
            .Where(directory => directory.Exists)
            .SelectMany(directory => directory.EnumerateFiles("*.tar"))
            .Where(file => IsArchiveName(Path.GetFileNameWithoutExtension(file.Name), archivePrefix))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => new Archive(file.Name, file.LastWriteTime, file.Length / (1024d * 1024d)))
            .ToArray();
    }

    private static bool IsArchiveName(string name, string archivePrefix)
    {
        var prefix = archivePrefix + "_";
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return DateTime.TryParseExact(name, LegacyArchiveFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }

        var stamp = name.AsSpan(prefix.Length);
        var suffix = stamp.LastIndexOf('_');
        if (suffix > 10 && int.TryParse(stamp[(suffix + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var sequence)
            && sequence >= 2)
        {
            stamp = stamp[..suffix];
        }

        return DateTime.TryParseExact(stamp, NamedArchiveFormats,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    public static async Task SaveAsync(Settings settings, TypedAppSettingsViewModel runtime)
    {
        RequireAdministrator();

        if (!TimeOnly.TryParseExact(settings.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidOperationException("Укажите время в формате HH:mm.");

        var plan = CreatePlan(settings, runtime, settings.Enabled);

        EnsurePrivateStorage();
        using var saveLock = new FileStream(Path.Combine(Storage, "save.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        await InvokeWorkerAsync(InstallWorker(), "-Register", plan, "Windows Task Scheduler не сохранил задание.");
    }

    public static async Task CreateBackupAsync(Settings settings, TypedAppSettingsViewModel runtime)
    {
        RequireAdministrator();
        var plan = CreatePlan(settings, runtime, validateBackup: true);
        EnsurePrivateStorage();

        string worker;
        using (new FileStream(Path.Combine(Storage, "save.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            worker = InstallWorker();

        await InvokeWorkerAsync(worker, "-Manual", plan, "Резервное копирование завершилось с ошибками. См. результат последнего запуска.");
    }

    private static void RequireAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Запустите Maintenance от имени администратора.");
    }

    private static string InstallWorker()
    {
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
        return installedScript;
    }

    private static string CreatePlan(Settings settings, TypedAppSettingsViewModel runtime, bool validateBackup)
    {
        if (settings.ArchiveLimit < 1)
            throw new InvalidOperationException("Archive limit должен быть положительным целым числом.");

        if (validateBackup && (settings.Databases.Length == 0 || !Path.IsPathFullyQualified(settings.Folder)))
            throw new InvalidOperationException("Укажите абсолютный путь к папке и выберите хотя бы одну базу.");

        if (settings.Folder.Length > 0 && !Path.IsPathFullyQualified(settings.Folder))
            throw new InvalidOperationException("Укажите абсолютный путь к папке.");

        var endpoints = validateBackup ? GetEndpoints(runtime) : [];
        var binaries = validateBackup ? FindBinaries(settings.Binaries) : settings.Binaries;
        var folder = settings.Folder.Length == 0 ? "" : Path.GetFullPath(settings.Folder);
        var configuredDatabases = validateBackup ? ConfiguredDatabases(runtime) : [];
        var caseCollisions = configuredDatabases.Concat(settings.Databases)
            .Distinct(StringComparer.Ordinal)
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return JsonSerializer.Serialize(new
        {
            settings.Enabled,
            Folder = folder,
            settings.Time,
            Frequency = settings.Frequency.ToString(),
            settings.ArchiveLimit,
            ArchiveNameFormats = new { Legacy = LegacyArchiveFormats, Named = NamedArchiveFormats },
            settings.Databases,
            Binaries = binaries,
            Entries = settings.Databases.Select(name =>
            {
                var legacyDirectory = LegacyDatabaseDirectory(name);
                var archivePrefix = FileSystemDatabaseName(name, legacyDirectory);
                return new
                {
                    Name = name,
                    Directory = caseCollisions.Contains(name) ? legacyDirectory : archivePrefix,
                    ArchivePrefix = archivePrefix,
                    LegacyDirectory = legacyDirectory
                };
            }).ToArray(),
            Endpoints = endpoints.Select(endpoint => new
            {
                endpoint.Host, endpoint.Port, endpoint.Username, endpoint.RootCertificate,
                SslMode = endpoint.SslMode switch
                {
                    SslMode.VerifyCA => "verify-ca",
                    SslMode.VerifyFull => "verify-full",
                    _ => endpoint.SslMode.ToString().ToLowerInvariant()
                }
            }).ToArray(),
            Passfile = string.Join("\n", endpoints.Where(endpoint => endpoint.Password.Length != 0).Select(endpoint =>
                string.Join(":", EscapePassfile(endpoint.Host), endpoint.Port.ToString(CultureInfo.InvariantCulture), "*",
                    EscapePassfile(endpoint.Username), EscapePassfile(endpoint.Password))))
        });
    }

    private static async Task InvokeWorkerAsync(string script, string mode, string plan, string fallbackError)
    {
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

        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, mode })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить Windows PowerShell.");
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(plan);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        var error = (await errorTask).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(error.Length > 0 ? error : fallbackError);
    }

    private sealed record Endpoint(string Host, int Port, string Username, string Password, SslMode SslMode, string? RootCertificate);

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
                    connection.SslMode, connection.RootCertificate)))
            .Distinct()
            .ToArray();
        if (endpoints.Length == 0 || endpoints.Any(endpoint => endpoint.Host == "*"))
            throw new InvalidOperationException("Укажите конкретные адреса серверов Main DB.");
        return endpoints;
    }

    private static string FindBinaries(string? configuredFolder)
    {
        static bool HasTools(string folder) => Path.IsPathFullyQualified(folder)
            && File.Exists(Path.Combine(folder, "pg_dump.exe"))
            && File.Exists(Path.Combine(folder, "pg_restore.exe"));

        if (!string.IsNullOrWhiteSpace(configuredFolder))
        {
            if (HasTools(configuredFolder))
                return Path.GetFullPath(configuredFolder);
            throw new InvalidOperationException($"В папке {configuredFolder} не найдены обе утилиты pg_dump.exe и pg_restore.exe.");
        }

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

        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\postgresql-x64-18");
        if (service?.GetValue("ImagePath") is string imagePath)
        {
            var match = ToolServicePath().Match(Environment.ExpandEnvironmentVariables(imagePath));
            var serviceFolder = match.Success ? Path.GetDirectoryName(match.Groups["exe"].Value) : null;
            if (serviceFolder is not null && HasTools(serviceFolder))
                return serviceFolder;
        }

        throw new InvalidOperationException("Укажите папку bin, в которой находятся pg_dump.exe и pg_restore.exe PostgreSQL 18.");
    }

    [GeneratedRegex("""^\s*(?:"(?<exe>[^"]+\.exe)"|(?<exe>.+?\.exe))(?:\s|$)""", RegexOptions.IgnoreCase)]
    private static partial Regex ToolServicePath();

    private static NpgsqlConnectionStringBuilder ParseConnection(string connectionString)
    {
        try { return new NpgsqlConnectionStringBuilder(connectionString); }
        catch (ArgumentException) { throw new InvalidOperationException("Проверьте формат строки подключения Main DB."); }
    }

    private static string FileSystemDatabaseName(string database, string fallback)
    {
        if (database.Length == 0 || database[^1] is '.' or ' ' || database.Any(char.IsControl) ||
            database.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 ||
            ReservedWindowsName().IsMatch(database.Split('.', 2)[0].TrimEnd(' ')))
        {
            return fallback;
        }

        return database;
    }

    [GeneratedRegex(@"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedWindowsName();

    private static string LegacyDatabaseDirectory(string database)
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
