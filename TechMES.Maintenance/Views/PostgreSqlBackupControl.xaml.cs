using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TechMES.Maintenance.Services;
using TechMES.Maintenance.ViewModels;
using ScheduleFrequency = TechMES.Maintenance.Services.PostgreSqlBackupService.ScheduleFrequency;

namespace TechMES.Maintenance.Views;

public partial class PostgreSqlBackupControl : UserControl
{
    private bool _initialized;
    private int _archiveRequest;
    private int _diagnosticsRequest;
    private string? _archiveFolder;
    private DatabaseChoice[] _databases = [];

    public PostgreSqlBackupControl()
    {
        InitializeComponent();
        ArchiveLimit.Text = PostgreSqlBackupService.DefaultArchiveLimit.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed record ArchiveList(IReadOnlyList<PostgreSqlBackupService.Archive> Entries, string? Error = null);

    public sealed class DatabaseChoice(string name) : ObservableObject
    {
        private bool _isChecked;
        private string _connectionStatus = "";

        public string Name { get; } = name;
        public bool IsChecked
        {
            get => _isChecked;
            set => SetProperty(ref _isChecked, value);
        }

        public string ConnectionStatus
        {
            get => _connectionStatus;
            set => SetProperty(ref _connectionStatus, value);
        }

        internal ArchiveList? Archived { get; private set; }
        public string ArchiveCount => Archived is { Error: null } list ? $"({list.Entries.Count})" : "";

        internal void SetArchives(ArchiveList? list)
        {
            Archived = list;
            OnPropertyChanged(nameof(ArchiveCount));
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
            return;

        if (!_initialized)
        {
            try
            {
                var settings = PostgreSqlBackupService.Load();
                if (settings is not null)
                {
                    DailySchedule.IsChecked = settings.Enabled && settings.Frequency == ScheduleFrequency.Daily;
                    WeeklySchedule.IsChecked = settings.Enabled && settings.Frequency == ScheduleFrequency.Weekly;
                    MonthlySchedule.IsChecked = settings.Enabled && settings.Frequency == ScheduleFrequency.Monthly;
                    BackupFolder.Text = settings.Folder;
                    BackupTime.Text = settings.Time;
                    ArchiveLimit.Text = settings.ArchiveLimit.ToString(CultureInfo.InvariantCulture);
                    ToolsFolder.Text = settings.Binaries ?? "";
                }

                PopulateDatabases(window, settings?.Databases ?? []);
            }
            catch (Exception ex)
            {
                BackupStatus.Text = ex.Message;
            }
            _initialized = true;
            await Task.WhenAll(CheckReadinessAsync(window), RefreshAsync());
            return;
        }

        await RefreshAsync();
    }

    private void PopulateDatabases(MainWindow window, string[] selected)
    {
        var database = ArchiveDatabases.SelectedItem as DatabaseChoice;
        var existing = _databases.ToDictionary(choice => choice.Name, StringComparer.Ordinal);
        var selectedNames = selected.ToHashSet(StringComparer.Ordinal);
        var choices = PostgreSqlBackupService.ConfiguredDatabases(window.TypedAppSettings)
            .Concat(selected)
            .Distinct(StringComparer.Ordinal)
            .Select(name => existing.GetValueOrDefault(name) ?? new DatabaseChoice(name))
            .ToArray();

        foreach (var choice in choices)
            choice.IsChecked = selectedNames.Contains(choice.Name);
        if (_databases.SequenceEqual(choices))
            return;

        _databases = choices;
        DatabaseChecklist.ItemsSource = choices;
        ArchiveDatabases.ItemsSource = choices;
        ArchiveDatabases.SelectedItem = choices.FirstOrDefault(choice => choice == database) ?? choices.FirstOrDefault();
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка для архивов PostgreSQL" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            BackupFolder.Text = dialog.FolderName;
            await RefreshAsync();
        }
    }

    private void OnBrowseToolsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка bin с pg_dump.exe и pg_restore.exe" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            ToolsFolder.Text = dialog.FolderName;
    }

    private void OnBackupInputChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
            return;

        ++_diagnosticsRequest;
        if (ReferenceEquals(sender, BackupFolder))
        {
            ++_archiveRequest;
            _archiveFolder = null;
            FolderStatus.Text = "";
            foreach (var choice in _databases)
                choice.SetArchives(null);
            ShowSelectedArchives();
        }
        foreach (var choice in _databases)
            choice.ConnectionStatus = "";
        ReadinessStatus.Text = "Параметры изменены. Нажмите «Проверить», чтобы обновить диагностику.";
    }

    private async void OnArchiveFolderLostFocus(object sender, RoutedEventArgs e)
    {
        if (_initialized && !string.Equals(_archiveFolder, BackupFolder.Text.Trim(), StringComparison.Ordinal))
            await RefreshAsync();
    }

    private async void OnCheckClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
            await CheckReadinessAsync(window);
    }

    private async Task CheckReadinessAsync(MainWindow window)
    {
        var request = ++_diagnosticsRequest;
        CheckButton.IsEnabled = false;
        ReadinessStatus.Text = "Проверка утилит, папки и подключения к PostgreSQL…";
        try
        {
            var result = await PostgreSqlBackupService.DiagnoseAsync(CurrentSettings(), window.TypedAppSettings);
            if (request == _diagnosticsRequest)
            {
                FolderStatus.Text = result.Folder;
                ReadinessStatus.Text = result.Readiness;
                var connections = result.Databases.ToDictionary(database => database.Name, StringComparer.Ordinal);
                foreach (var choice in _databases)
                    choice.ConnectionStatus = connections.GetValueOrDefault(choice.Name)?.Status ?? "";
            }
        }
        catch (Exception ex)
        {
            if (request == _diagnosticsRequest)
                ReadinessStatus.Text = ex.Message;
        }
        finally
        {
            CheckButton.IsEnabled = true;
        }
    }

    private async void OnCreateBackupClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
            return;

        Editor.IsEnabled = false;
        BackupStatus.Text = "Создание резервных копий…";
        try
        {
            await PostgreSqlBackupService.CreateBackupAsync(CurrentSettings(), window.TypedAppSettings);
            BackupStatus.Text = "Ручное резервное копирование завершено.";
        }
        catch (Exception ex)
        {
            BackupStatus.Text = ex.Message;
        }
        finally
        {
            await RefreshAsync();
            Editor.IsEnabled = true;
        }
    }

    private void OnScheduleFrequencyChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
            return;

        if (sender is CheckBox { IsChecked: true } selected)
        {
            DailySchedule.IsChecked = ReferenceEquals(DailySchedule, selected);
            WeeklySchedule.IsChecked = ReferenceEquals(WeeklySchedule, selected);
            MonthlySchedule.IsChecked = ReferenceEquals(MonthlySchedule, selected);
        }

        BackupStatus.Text = "Расписание изменено. Нажмите «Сохранить».";
    }

    private PostgreSqlBackupService.Settings CurrentSettings()
    {
        if (!int.TryParse(ArchiveLimit.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var limit) || limit < 1)
            throw new InvalidOperationException("Archive limit должен быть положительным целым числом.");

        ScheduleFrequency? frequency = DailySchedule.IsChecked == true ? ScheduleFrequency.Daily
            : WeeklySchedule.IsChecked == true ? ScheduleFrequency.Weekly
            : MonthlySchedule.IsChecked == true ? ScheduleFrequency.Monthly
            : null;

        return new PostgreSqlBackupService.Settings(frequency.HasValue, BackupFolder.Text.Trim(),
            BackupTime.Text.Trim(), SelectedDatabases(), ToolsFolder.Text.Trim(), frequency ?? ScheduleFrequency.Daily, limit);
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
            return;

        Editor.IsEnabled = false;
        BackupStatus.Text = "Сохранение задания…";
        try
        {
            var settings = CurrentSettings();
            await PostgreSqlBackupService.SaveAsync(settings, window.TypedAppSettings);
            PopulateDatabases(window, settings.Databases);
            var interval = settings.Frequency switch
            {
                ScheduleFrequency.Weekly => "По понедельникам",
                ScheduleFrequency.Monthly => "Первого числа каждого месяца",
                _ => "Ежедневно"
            };
            BackupStatus.Text = settings.Enabled
                ? $"Задание Windows сохранено. {interval} в {settings.Time}."
                : "Расписание выключено.";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            BackupStatus.Text = ex.Message;
        }
        finally
        {
            Editor.IsEnabled = true;
        }
    }

    private string[] SelectedDatabases() => _databases
        .Where(choice => choice.IsChecked)
        .Select(choice => choice.Name)
        .ToArray();

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
        {
            try { PopulateDatabases(window, SelectedDatabases()); }
            catch (Exception ex) { BackupStatus.Text = ex.Message; }
        }
        await RefreshAsync();
    }

    private void OnDatabaseSelected(object sender, SelectionChangedEventArgs e) => ShowSelectedArchives();

    private void ShowSelectedArchives()
    {
        var archiveList = (ArchiveDatabases.SelectedItem as DatabaseChoice)?.Archived;
        Archives.ItemsSource = archiveList?.Entries;
        ArchiveStatus.Text = archiveList?.Error ?? (archiveList is { Entries.Count: 0 } ? "Архивов пока нет." : "");
    }

    private async Task RefreshAsync()
    {
        var request = ++_archiveRequest;
        var folder = _archiveFolder = BackupFolder.Text.Trim();
        var choices = _databases;
        ArchiveStatus.Text = "Чтение архивов…";

        try
        {
            var result = await Task.Run(() =>
            {
                var databases = choices.Select(choice => (Choice: choice, Archives: ReadArchives(folder, choice.Name))).ToArray();
                return (Databases: databases, LastRun: ReadLastRun());
            });
            if (request != _archiveRequest)
                return;

            foreach (var database in result.Databases)
                database.Choice.SetArchives(database.Archives);
            ShowSelectedArchives();
            LastRunStatus.Text = result.LastRun;
        }
        catch (Exception ex)
        {
            if (request == _archiveRequest)
                ArchiveStatus.Text = ex.Message;
        }
    }

    private static ArchiveList ReadArchives(string folder, string database)
    {
        try
        {
            return new ArchiveList(PostgreSqlBackupService.ListArchives(folder, database));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new ArchiveList([], ex.Message);
        }
    }

    private static string ReadLastRun()
    {
        try
        {
            return File.Exists(PostgreSqlBackupService.LastRunPath)
                ? File.ReadAllText(PostgreSqlBackupService.LastRunPath)
                : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Журнал последнего запуска недоступен. " + ex.Message;
        }
    }
}
