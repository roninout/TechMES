using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TechMES.Maintenance.Services;

namespace TechMES.Maintenance.Views;

public partial class PostgreSqlBackupControl : UserControl
{
    private bool _initialized;
    private int _archiveRequest;
    private int _diagnosticsRequest;

    public PostgreSqlBackupControl() => InitializeComponent();

    public sealed class DatabaseChoice(string name, bool isChecked)
    {
        public string Name { get; } = name;
        public bool IsChecked { get; set; } = isChecked;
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
                    ScheduleEnabled.IsChecked = settings.Enabled;
                    BackupFolder.Text = settings.Folder;
                    BackupTime.Text = settings.Time;
                    ToolsFolder.Text = settings.Binaries ?? "";
                }

                PopulateDatabases(window, settings?.Databases ?? []);
            }
            catch (Exception ex)
            {
                BackupStatus.Text = ex.Message;
            }
            _initialized = true;
            await CheckReadinessAsync(window);
        }

        await RefreshAsync();
    }

    private void PopulateDatabases(MainWindow window, string[] selected)
    {
        var database = (ArchiveDatabases.SelectedItem as DatabaseChoice)?.Name;
        var choices = PostgreSqlBackupService.ConfiguredDatabases(window.TypedAppSettings)
            .Concat(selected)
            .Distinct(StringComparer.Ordinal)
            .Select(name => new DatabaseChoice(name, selected.Contains(name, StringComparer.Ordinal)))
            .ToArray();

        DatabaseChecklist.ItemsSource = choices;
        ArchiveDatabases.ItemsSource = choices;
        ArchiveDatabases.SelectedItem = choices.FirstOrDefault(choice => choice.Name == database) ?? choices.FirstOrDefault();
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка для архивов PostgreSQL" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            BackupFolder.Text = dialog.FolderName;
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
        if (ReferenceEquals(sender, ToolsFolder) || !CheckButton.IsEnabled)
            ToolsStatus.Text = "";
        ReadinessStatus.Text = "Параметры изменены. Нажмите «Проверить», чтобы обновить диагностику.";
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
        ToolsStatus.Text = "Проверка утилит, папки и подключения к PostgreSQL…";
        ReadinessStatus.Text = "";
        try
        {
            var result = await PostgreSqlBackupService.DiagnoseAsync(CurrentSettings(), window.TypedAppSettings);
            if (request == _diagnosticsRequest)
            {
                ToolsStatus.Text = result.Tools;
                ReadinessStatus.Text = result.Readiness;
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

    private PostgreSqlBackupService.Settings CurrentSettings() => new(
        ScheduleEnabled.IsChecked == true, BackupFolder.Text.Trim(), BackupTime.Text.Trim(),
        SelectedDatabases(), ToolsFolder.Text.Trim());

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
            BackupStatus.Text = settings.Enabled
                ? $"Задание Windows сохранено. Ежедневно в {settings.Time}."
                : "Ежедневное задание выключено.";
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

    private string[] SelectedDatabases() => DatabaseChecklist.Items.Cast<DatabaseChoice>()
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

    private async void OnDatabaseSelected(object sender, SelectionChangedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var request = ++_archiveRequest;
        var database = (ArchiveDatabases.SelectedItem as DatabaseChoice)?.Name;
        var folder = BackupFolder.Text.Trim();
        Archives.ItemsSource = null;
        ArchiveStatus.Text = "Чтение архивов…";

        try
        {
            var result = await Task.Run(() =>
            {
                var entries = database is null ? [] : PostgreSqlBackupService.ListArchives(folder, database);
                var lastRun = File.Exists(PostgreSqlBackupService.LastRunPath)
                    ? File.ReadAllText(PostgreSqlBackupService.LastRunPath)
                    : "";
                return (entries, lastRun);
            });
            if (request != _archiveRequest)
                return;

            Archives.ItemsSource = result.entries;
            ArchiveStatus.Text = result.entries.Count == 0 ? "Архивов пока нет." : $"Архивов: {result.entries.Count}";
            LastRunStatus.Text = result.lastRun;
        }
        catch (Exception ex)
        {
            if (request == _archiveRequest)
                ArchiveStatus.Text = ex.Message;
        }
    }
}
