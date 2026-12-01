using System.Windows;
using Wpf.Ui.Controls;

namespace TechMES.Maintenance.Views;

internal enum PostgreSqlHelpTopic
{
    Setup,
    InitialStandby,
    Controllers
}

public partial class PostgreSqlSetupHelpWindow : FluentWindow
{
    public PostgreSqlSetupHelpWindow() : this(PostgreSqlHelpTopic.Setup)
    {
    }

    internal PostgreSqlSetupHelpWindow(PostgreSqlHelpTopic topic)
    {
        InitializeComponent();

        switch (topic)
        {
            case PostgreSqlHelpTopic.InitialStandby:
                Title = "Шаг 0. Создание первого Standby";
                Height = 560;
                SetupHelp.Visibility = Visibility.Collapsed;
                InitialStandbyHelp.Visibility = Visibility.Visible;
                break;
            case PostgreSqlHelpTopic.Controllers:
                Title = "Шаг 1. Проверка контроллеров";
                Height = 620;
                SetupHelp.Visibility = Visibility.Collapsed;
                ControllersHelp.Visibility = Visibility.Visible;
                break;
        }
    }
}
