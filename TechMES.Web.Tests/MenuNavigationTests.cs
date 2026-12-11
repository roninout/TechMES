using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TechMES.Web.Settings;
using TechMES.Web.State;

namespace TechMES.Web.Tests;

public sealed class MenuNavigationTests
{
    [Fact]
    public void LauncherMenuAndThemeFollowInternalNavigation()
    {
        var menu = CreateMenu("recipes?menu=items%3Arecipes%2Cscanqr%2Cunknown&theme=dark");

        Assert.Equal(new[] { "recipes", "scanqr" }, menu.Items.Select(item => item.Id));
        Assert.Equal("standard-dark", MenuNavigation.ReadInitialTheme(menu.Uri));
        var uri = new Uri("https://techmes.com" + menu.GetUri("/recipes?recipeId=3#editor"));
        var query = QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal("items:recipes,scanqr,unknown", query["menu"].ToString());
        Assert.Equal("dark", query["theme"].ToString());
        Assert.Equal("3", query["recipeId"].ToString());
        Assert.Equal("#editor", uri.Fragment);
        Assert.Equal("https://other.example/", menu.GetUri("https://other.example/"));
    }

    [Fact]
    public void NamedProfileAndExplicitDestinationKeepTheirBehavior()
    {
        var menu = CreateMenu("recipes?menu=recipes&theme=light");

        Assert.Equal("recipes", Assert.Single(menu.Items).Id);
        Assert.Equal("/equipment?menu=full&theme=dark", menu.GetUri("/equipment?menu=full&theme=dark"));
        Assert.Equal("standard", MenuNavigation.ReadInitialTheme(menu.Uri));

        var ordinary = CreateMenu("equipment");
        Assert.Contains(ordinary.Items, item => item.Id == "equipment");
        Assert.Equal("/recipes", ordinary.GetUri("/recipes"));
        Assert.Null(MenuNavigation.ReadInitialTheme(ordinary.Uri));
    }

    private static MenuNavigation CreateMenu(string relativeUri) => new(new TestNavigation(relativeUri), new TestProfiles());

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation(string relativeUri) => Initialize("https://techmes.com/", "https://techmes.com/" + relativeUri);
    }

    private sealed class TestProfiles : IOptionsMonitor<MenuProfileOptions>
    {
        public MenuProfileOptions CurrentValue { get; } = new() { Profiles = { ["recipes"] = ["recipes"] } };
        public MenuProfileOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<MenuProfileOptions, string?> listener) => null;
    }
}
