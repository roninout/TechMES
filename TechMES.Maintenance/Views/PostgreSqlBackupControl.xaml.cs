using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TechMES.Maintenance.Services;

namespace TechMES.Maintenance.Views;

public partial class PostgreSqlBackupControl : UserControl
{
    private bool _initialized;
    private string _savedFolder = "";
    private int _archiveRequest;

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
                    BackupFolder.Text = _savedFolder = settings.Folder;
                    BackupTime.Text = settings.Time;
                }

                PopulateDatabases(window, settings?.Databases ?? []);
                _initialized = true;
            }
            catch (Exception ex)
            {
                BackupStatus.Text = ex.Message;
            }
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

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
            return;

        Editor.IsEnabled = false;
        BackupStatus.Text = "Сохранение задания…";
        try
        {
            var selected = SelectedDatabases();
            var settings = new PostgreSqlBackupService.Settings(ScheduleEnabled.IsChecked == true,
                BackupFolder.Text.Trim(), BackupTime.Text.Trim(), selected);
            await PostgreSqlBackupService.SaveAsync(settings, window.TypedAppSettings);
            _savedFolder = PostgreSqlBackupService.Load()!.Folder;
            PopulateDatabases(window, selected);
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
        var folder = _savedFolder;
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
