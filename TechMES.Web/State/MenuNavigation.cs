using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TechMES.Contracts.Web;
using TechMES.Web.Settings;

namespace TechMES.Web.State;

/// <summary>
/// Навигация с сохранением профиля меню в URL.
/// Использует существующий NavigationManager; маршрутизация и NavigationLock остаются штатными.
/// </summary>
public sealed class MenuNavigation(NavigationManager navigation, IOptionsMonitor<MenuProfileOptions> options)
{
    public string Uri => navigation.Uri;

    /// <summary>
    /// Передаёт существующим подписчикам Equipment штатное событие навигации.
    /// </summary>
    public event EventHandler<LocationChangedEventArgs> LocationChanged
    {
        add => navigation.LocationChanged += value;
        remove => navigation.LocationChanged -= value;
    }

    public string ProfileName => ReadProfile(options.CurrentValue);

    /// <summary>
    /// Возвращает пункты выбранного профиля в установленном порядке главного меню.
    /// Неизвестные идентификаторы пунктов из конфигурации игнорируются.
    /// </summary>
    public IReadOnlyList<MainMenuItem> Items
    {
        get
        {
            var settings = options.CurrentValue;
            var profile = ReadProfile(settings);

            if (profile == "full")
                return MainMenuItems.All;

            var allowed = profile.StartsWith(MainMenuItems.CustomPrefix, StringComparison.OrdinalIgnoreCase)
                ? profile[MainMenuItems.CustomPrefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : settings.Profiles.FirstOrDefault(pair => pair.Key.Equals(profile, StringComparison.OrdinalIgnoreCase)).Value ?? [];

            return MainMenuItems.All.Where(item => allowed.Contains(item.Id, StringComparer.OrdinalIgnoreCase)).ToArray();
        }
    }

    /// <summary>
    /// Без параметра, при пустом или неизвестном профиле используется полное меню.
    /// Регистр имени профиля не учитывается.
    /// </summary>
    private string ReadProfile(MenuProfileOptions settings)
    {
        var query = QueryHelpers.ParseQuery(new System.Uri(navigation.Uri).Query);

        if (!query.TryGetValue("menu", out var values) || values.Count != 1)
            return "full";

        var requested = values[0]?.Trim();

        if (string.Equals(requested, "full", StringComparison.OrdinalIgnoreCase))
            return "full";

        if (requested?.StartsWith(MainMenuItems.CustomPrefix, StringComparison.OrdinalIgnoreCase) == true)
            return requested;

        return settings.Profiles.Keys.FirstOrDefault(key => key.Equals(requested, StringComparison.OrdinalIgnoreCase)) ?? "full";
    }

    /// <summary>Начальная тема окна WebPage. Без параметра действует сохранённый выбор пользователя.</summary>
    public static string? ReadInitialTheme(string uri)
    {
        var query = QueryHelpers.ParseQuery(new System.Uri(uri).Query);
        if (!query.TryGetValue("theme", out var values) || values.Count != 1)
            return null;

        return values[0]?.ToLowerInvariant() switch
        {
            "dark" => "standard-dark",
            "light" => "standard",
            _ => null
        };
    }

    /// <summary>Переносит профиль меню и начальную тему во внутренние ссылки.</summary>
    public string GetUri(string uri)
    {
        var destination = navigation.ToAbsoluteUri(uri);
        var appBase = new System.Uri(navigation.BaseUri);

        if (!appBase.IsBaseOf(destination))
            return uri;

        var target = QueryHelpers.ParseQuery(destination.Query);
        var current = QueryHelpers.ParseQuery(new System.Uri(navigation.Uri).Query);
        if (!target.ContainsKey("menu") && current.ContainsKey("menu"))
            uri = QueryHelpers.AddQueryString(uri, "menu", ProfileName);

        if (!target.ContainsKey("theme") && ReadInitialTheme(navigation.Uri) is { } theme)
            uri = QueryHelpers.AddQueryString(uri, "theme", theme == "standard-dark" ? "dark" : "light");

        return uri;
    }

    /// <summary>
    /// Выполняет один штатный переход сразу на адрес с профилем меню.
    /// Параметры forceLoad и replace сохраняют существующее поведение вызовов.
    /// </summary>
    public void NavigateTo(string uri, bool forceLoad = false, bool replace = false)
    {
        navigation.NavigateTo(GetUri(uri), forceLoad, replace);
    }

    /// <summary>
    /// Сохраняет существующее чтение относительного адреса компонентами проекта.
    /// </summary>
    public string ToBaseRelativePath(string uri)
    {
        return navigation.ToBaseRelativePath(uri);
    }
}
