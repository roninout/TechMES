namespace TechMES.Contracts.Web;

/// <summary>
/// Определение пункта главного меню.
/// Для Scan QR вместо ссылки вызывается существующий обработчик.
/// </summary>
public sealed record MainMenuItem(string Id, string Title, string Icon, string Path);

/// <summary>
/// Единый порядок и оформление пунктов верхнего меню.
/// </summary>
public static class MainMenuItems
{
    public const string CustomPrefix = "items:";

    public static IReadOnlyList<MainMenuItem> All { get; } = Array.AsReadOnly<MainMenuItem>(
    [
        new("equipment", "Equipment", "precision_manufacturing", "/equipment"),
        new("alarms", "Alarm", "notification_important", "/alarms"),
        new("events", "Events", "event_note", "/events"),
        new("soe", "SOE", "timeline", "/soe"),
        new("calculations", "Calculations", "calculate", "/calculations"),
        new("recipes", "Recipes", "menu_book", "/recipes"),
        new("pages", "Pages", "dashboard", "/pages"),
        new("messages", "Messages", "mail", "/messages"),
        new("scanqr", "Scan QR", "qr_code_scanner", "")
    ]);
}
