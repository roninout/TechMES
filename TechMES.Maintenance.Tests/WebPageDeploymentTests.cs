using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TechMES.Maintenance.Models;
using TechMES.Maintenance.Services;

namespace TechMES.Maintenance.Tests;

public sealed class WebPageDeploymentTests
{
    [Fact]
    public void PackageGeneratesWebPageAndIncludesItsHashOnlyForTheSelectedServer()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var options = new PackageDeploymentOptions
            {
                OutputFolder = folder.FullName,
                ArchivePath = Path.Combine(folder.FullName, "source.zip"),
                Primary = new() { Name = "Primary", ComputerName = "primary", InstallRoot = @"D:\TechMES", UpdateRuntime = false, UpdateCalc = false, UpdateWeb = false, UpdateWebPage = true },
                Secondary = new() { Name = "Secondary", ComputerName = "secondary", InstallRoot = @"D:\TechMES", UpdateRuntime = false, UpdateCalc = false }
            };
            options.WebPage.SelectedMenuItems = ["recipes"];
            options.WebPage.Theme = "dark";

            using (var source = ZipFile.Open(options.ArchivePath, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(source.CreateEntry("manifest.json").Open()))
                writer.Write("""{"Format":1,"Runtime":"win-x64","SelfContained":true,"Components":[{"Key":"web"}]}""");

            var updater = Path.Combine(folder.FullName, "Update-TechMESServer.ps1");
            File.WriteAllText(updater, DeploymentPackageService.EmbeddedProfileMarker);

            var kit = new DeploymentPackageService().Prepare(options, updater);
            Assert.False(File.Exists(Path.Combine(folder.FullName, WebPageScript.FileName)));
            using var archive = ZipFile.OpenRead(kit.ArchivePath);
            using var entry = archive.GetEntry(WebPageScript.PackageEntry)!.Open();
            using var script = new MemoryStream();
            entry.CopyTo(script);
            var scriptBytes = script.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(scriptBytes));

            Assert.Contains("https://techmes.com:7163/recipes?menu=items%3Arecipes&theme=dark",
                Encoding.UTF8.GetString(scriptBytes));
            Assert.Equal(scriptBytes, File.ReadAllBytes(WebPageScript.Write(options)));
            using var primary = ReadEmbeddedProfile(kit.Directory, "Primary");
            using var secondary = ReadEmbeddedProfile(kit.Directory, "Secondary");
            Assert.Equal(0, primary.RootElement.GetProperty("Components").GetArrayLength());
            Assert.Equal(hash, primary.RootElement.GetProperty("WebPageSha256").GetString());
            Assert.Equal(JsonValueKind.Null, secondary.RootElement.GetProperty("WebPageSha256").ValueKind);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void OlderDeploymentProfilesGetTheFullMenuAndDoNotInstallTheLauncher()
    {
        var options = JsonSerializer.Deserialize<PackageDeploymentOptions>("{}")!;

        Assert.False(options.Primary.UpdateWebPage);
        Assert.False(options.Secondary.UpdateWebPage);
        Assert.Equal("https://techmes.com:7163/equipment?menu=full&theme=light", options.WebPage.GetLaunchUri().AbsoluteUri);
    }

    private static JsonDocument ReadEmbeddedProfile(string directory, string name)
    {
        var script = File.ReadAllText(Path.Combine(directory, $"Deploy-{name}.ps1"));
        var encoded = Regex.Match(script, "'([^']+)'").Groups[1].Value;
        return JsonDocument.Parse(Convert.FromBase64String(encoded));
    }
}
