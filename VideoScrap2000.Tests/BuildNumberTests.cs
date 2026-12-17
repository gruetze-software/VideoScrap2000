using System.Reflection;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class BuildNumberTests
{
    [Fact]
    public void AppAndCoreUseTheSharedSourceBuildWithoutChangingTheMarketingVersion()
    {
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Directory.Build.props"));
        var configured = XDocument.Load(source).Root!.Element("PropertyGroup")!.Element("VideoScrapBuildNumber")!.Value;
        Assert.Equal(configured, BuildInfo.Number);
        var app = typeof(BuildInfo).Assembly;
        Assert.Equal(configured + ".0", app.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version);
        Assert.Equal(configured, typeof(MovieManager).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "BuildNumber").Value);
        Assert.Equal(app.GetName().Version!.ToString(3) + "+build." + configured,
            app.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
    }

    [AvaloniaFact]
    public void AboutAndDiagnosticExportIdentifyTheSameBuild()
    {
        var window = new AboutWindow();
        try
        {
            Assert.Equal(string.Format(Locale.T("Version {0} · Build {1}"),
                typeof(AboutWindow).Assembly.GetName().Version!.ToString(3), BuildInfo.Number),
                window.FindControl<TextBlock>("VersionText")!.Text);
            using var protocol = new DebugProtocol();
            Assert.Contains("Build: " + BuildInfo.Number, protocol.Snapshot());
        }
        finally { window.Close(); }
    }
}
