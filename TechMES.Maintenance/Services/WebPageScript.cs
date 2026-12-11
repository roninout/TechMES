using System.IO;
using System.Text;
using TechMES.Maintenance.Models;

namespace TechMES.Maintenance.Services;

internal static class WebPageScript
{
    public const string FileName = "WebPage.ps1";
    public const string PackageEntry = "Launchers/" + FileName;
    private const string DefaultAddress = "'https://techmes.com:7163' # Maintenance profile";

    public static byte[] Generate(WebPageOptions options)
    {
        var address = options.GetLaunchUri().AbsoluteUri.Replace("'", "''", StringComparison.Ordinal);
        using var stream = typeof(WebPageScript).Assembly.GetManifestResourceStream("TechMES.Maintenance.WebPage.ps1")
            ?? throw new InvalidOperationException("Отсутствует шаблон WebPage.ps1.");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd();
        if (template.Split(DefaultAddress, StringSplitOptions.None).Length != 2)
            throw new InvalidDataException("Шаблон WebPage.ps1 содержит неверный маркер адреса.");

        var script = template.Replace(DefaultAddress, $"'{address}' # Maintenance profile", StringComparison.Ordinal);
        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(script)];
    }

    public static string Write(PackageDeploymentOptions options)
    {
        options.ValidateOutputFolder();
        var bytes = Generate(options.WebPage);
        Directory.CreateDirectory(options.OutputFolder);
        var path = Path.Combine(options.OutputFolder, FileName);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return path;
    }
}
