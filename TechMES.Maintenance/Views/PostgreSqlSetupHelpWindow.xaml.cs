using System.Windows;
using Wpf.Ui.Controls;

namespace TechMES.Maintenance.Views;

public partial class PostgreSqlSetupHelpWindow : FluentWindow
{
    public PostgreSqlSetupHelpWindow(bool showInitialStandby = false)
    {
        InitializeComponent();

        if (!showInitialStandby)
            return;

        Title = "Создание первого Standby";
        Height = 460;
        SetupHelp.Visibility = Visibility.Collapsed;
        InitialStandbyHelp.Visibility = Visibility.Visible;
    }
}
