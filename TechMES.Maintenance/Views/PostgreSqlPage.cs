using System.Windows.Controls;

namespace TechMES.Maintenance.Views;

/// <summary>Размещает редактор PostgreSQL с его собственным DataContext в боковой навигации.</summary>
public sealed class PostgreSqlPage : UserControl
{
    public PostgreSqlPage()
    {
        Content = new PostgreSqlSetupControl();
    }
}
