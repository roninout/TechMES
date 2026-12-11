using System.IO;
using System.Text.Json.Serialization;
using TechMES.Contracts.Web;

namespace TechMES.Maintenance.Models;

public sealed class WebPageOptions
{
    public string Address { get; set; } = "https://techmes.com:7163";
    public string Theme { get; set; } = "light";

    [JsonIgnore]
    public IReadOnlyList<WebPageMenuChoice> Menu { get; } = MainMenuItems.All
        .Select(item => new WebPageMenuChoice(item)).ToArray();

    public string[] SelectedMenuItems
    {
        get => Menu.Where(choice => choice.IsSelected).Select(choice => choice.Item.Id).ToArray();
        set
        {
            var selected = new HashSet<string>(value ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var choice in Menu)
                choice.IsSelected = selected.Contains(choice.Item.Id);
        }
    }

    internal Uri GetLaunchUri()
    {
        if (!Uri.TryCreate(Address, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")
            || address.AbsolutePath != "/" || address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
            throw new InvalidDataException("Укажите базовый адрес Web, например https://techmes.com:7163.");

        if (Theme is not ("light" or "dark"))
            throw new InvalidDataException("Выберите светлую или тёмную тему.");

        var selected = Menu.Where(choice => choice.IsSelected).Select(choice => choice.Item).ToArray();
        var startPage = selected.FirstOrDefault(item => item.Path.Length != 0)?.Path ?? "/";
        var menu = selected.Length == Menu.Count ? "full" : MainMenuItems.CustomPrefix + string.Join(',', selected.Select(item => item.Id));
        return new UriBuilder(address) { Path = startPage, Query = "menu=" + Uri.EscapeDataString(menu) + "&theme=" + Theme }.Uri;
    }
}

public sealed class WebPageMenuChoice(MainMenuItem item)
{
    public MainMenuItem Item { get; } = item;
    public bool IsSelected { get; set; } = true;
}
