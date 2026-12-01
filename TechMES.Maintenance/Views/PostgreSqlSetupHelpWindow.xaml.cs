using System.Windows;
using Wpf.Ui.Controls;

namespace TechMES.Maintenance.Views;

internal enum PostgreSqlHelpTopic
{
    Setup,
    InitialStandby,
    Controllers,
    Replication,
    SwitchoverReadiness,
    AutomaticFailover
}

public partial class PostgreSqlSetupHelpWindow : FluentWindow
{
    public PostgreSqlSetupHelpWindow() : this(PostgreSqlHelpTopic.Setup)
    {
    }

    internal PostgreSqlSetupHelpWindow(PostgreSqlHelpTopic topic)
    {
        InitializeComponent();

        if (topic == PostgreSqlHelpTopic.Setup)
            return;

        var (title, height, section) = topic switch
        {
            PostgreSqlHelpTopic.InitialStandby => ("Шаг 0. Создание первого Standby", 560, InitialStandbyHelp),
            PostgreSqlHelpTopic.Controllers => ("Шаг 1. Проверка контроллеров", 620, ControllersHelp),
            PostgreSqlHelpTopic.Replication => ("Шаг 2. Проверка репликации и Main DB", 520, ReplicationHelp),
            PostgreSqlHelpTopic.SwitchoverReadiness => ("Шаг 3. Готовность к плановому переключению", 520, SwitchoverReadinessHelp),
            PostgreSqlHelpTopic.AutomaticFailover => ("Шаг 4. Автопереключение и автовозврат", 620, AutomaticFailoverHelp),
            _ => throw new ArgumentOutOfRangeException(nameof(topic))
        };

        Title = title;
        Height = height;
        SetupHelp.Visibility = Visibility.Collapsed;
        section.Visibility = Visibility.Visible;
    }
}
