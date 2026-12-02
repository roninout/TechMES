using System.Windows;

namespace TechMES.Maintenance.Views;

/// <summary>Настройки и проверки Host; действия обслуживает общее окно Maintenance.</summary>
public partial class HostSetupPage : MaintenancePageControl
{
    public HostSetupPage() => InitializeComponent();

    private void OnHostContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
        {
            // Длинная вкладка прокручивается и оставляет отчёту четверть рабочей области.
            HostTabs.MaxHeight = e.NewSize.Height * 0.75;
        }
    }

    private async void OnHostPageLoaded(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
            await window.LoadHostSetupAsync();
    }

    private void OnHostHelpClick(object sender, RoutedEventArgs e)
    {
        var help = new HostSetupHelpWindow { Owner = Window.GetWindow(this) };
        help.ShowDialog();
    }
}
