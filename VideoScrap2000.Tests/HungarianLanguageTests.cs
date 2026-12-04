using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class HungarianLanguageTests
{
    [Theory]
    [InlineData("hu-HU", "hu", "hu-HU")]
    [InlineData("hu", "hu", "hu-HU")]
    [InlineData("hu_HU", "hu", "hu-HU")]
    [InlineData("de-AT", "de", "de-DE")]
    [InlineData("sv-SE", "en", "en-US")]
    public void AutomaticInterfaceUsesHungarianClientAndFallsBackToEnglish(string client, string code, string culture)
    {
        Assert.Equal(code, LanguagePreferences.InterfaceLanguage(client));
        Assert.Equal(culture, LanguagePreferences.Resolve("System", clientCulture: client));
        Assert.Equal("en-US", LanguagePreferences.Resolve("en", clientCulture: client));
        Assert.Equal("hu-HU", LanguagePreferences.Resolve("hu", clientCulture: "en-US"));
        Assert.Equal("hu", LanguagePreferences.FromIndex(LanguagePreferences.ToIndex("hu")));
        Assert.Equal("hu-HU", LanguagePreferences.ResolveContent("System", "hu-HU"));
    }

    [AvaloniaFact]
    public void HungarianCanTranslateResourcesAndFormattedStatusesFromEverySupportedLanguage()
    {
        var previous = Locale.Language;
        try
        {
            foreach (var source in new[] { "42 Filme geladen.", "Loaded 42 movies.", "42 film betöltve." })
            {
                Locale.Apply("hu");
                Assert.Equal("42 film betöltve.", Locale.T(source));
                Locale.Apply("en");
                Assert.Equal("Loaded 42 movies.", Locale.T(source));
                Locale.Apply("de");
                Assert.Equal("42 Filme geladen.", Locale.T(source));
            }
            Locale.Apply("hu");
            Assert.Equal("Beállítások", Locale.T("Settings"));
            Assert.Equal("Beállítások", Avalonia.Application.Current!.Resources[Locale.Key("Einstellungen")]);
            Assert.Equal("hu-HU", Locale.Culture.Name);
        }
        finally { Locale.Apply(previous); }
    }

    [Fact]
    public void SubmittedHungarianTranslationCoversEveryKeyAndPreservesPlaceholders()
    {
        var assembly = typeof(Locale).Assembly;
        Dictionary<string, string> Read(string language)
        {
            using var stream = assembly.GetManifestResourceStream($"VideoScrap2000.Localization.{language}.json")!;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        }
        var english = Read("en");
        var hungarian = Read("hu");
        Assert.Equal(english.Keys.Order(), hungarian.Keys.Order());
        foreach (var (key, value) in english)
        {
            Assert.False(string.IsNullOrWhiteSpace(hungarian[key]), key);
            Assert.Equal(Regex.Matches(value, @"\{\d+\}").Select(match => match.Value).Order(),
                Regex.Matches(hungarian[key], @"\{\d+\}").Select(match => match.Value).Order());
        }
    }

    [AvaloniaFact]
    public void SettingsPreviewShowsHungarianStaticLabelsAndFlagsAndCancelRestoresEnglish()
    {
        var previous = Locale.Language;
        using var model = new MainViewModel(settings: new AppSettings { Language = "en" });
        var main = new MainWindow(model, initialize: false);
        var settings = new SettingsWindow(model);
        main.Show(); settings.Show(main);
        try
        {
            var languages = settings.FindControl<ComboBox>("InterfaceLanguage")!;
            Assert.Equal(4, languages.Items.Count);
            for (var index = 1; index < 4; index++)
            {
                var row = Assert.IsType<StackPanel>(Assert.IsType<ComboBoxItem>(languages.Items[index]).Content);
                Assert.NotNull(Assert.IsType<Image>(row.Children[0]).Source);
            }
            languages.SelectedIndex = 3;
            settings.UpdateLayout(); main.UpdateLayout();
            Assert.Equal("hu", Locale.Language);
            Assert.Equal("Hely a nagy filmeknek.", model.EmptyTitle);
            Assert.Equal("Beállítások", settings.Title);
            var labels = settings.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).OfType<string>().ToArray();
            Assert.DoesNotContain("Einstellungen", labels);
            var selected = Assert.IsType<StackPanel>(Assert.IsType<ComboBoxItem>(languages.SelectedItem).Content);
            Assert.Equal("Magyar", Assert.Single(selected.Children.OfType<TextBlock>()).Text);
            Assert.Contains(main.GetVisualDescendants().OfType<Button>(), button => button.Content?.ToString() == "Beállítások");
            foreach (var (window, name, expected) in new[] { ((Window)main, "MovieSort", "Hozzáadás dátuma"), ((Window)settings, "ThemeSelection", "Rendszer") })
            {
                var selection = window.FindControl<ComboBox>(name)!;
                var label = Assert.IsType<TextBlock>(Assert.IsType<ComboBoxItem>(selection.SelectedItem).Content);
                Assert.Equal(expected, label.Text);
                Assert.NotNull(selection.SelectionBoxItemTemplate);
                Assert.Contains(selection.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == expected);
            }
            var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../artifacts/hungarian-ui"));
            Directory.CreateDirectory(artifacts);
            void Capture(Window window, string name)
            {
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(artifacts, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            Capture(settings, "settings-hu");
            Capture(main, "main-hu");
            var about = new AboutWindow();
            try { about.Show(main); Capture(about, "about-hu"); }
            finally { about.Close(); }
            settings.Close();
            Assert.Equal("en", Locale.Language);
            Assert.Equal("Settings", Locale.T("Einstellungen"));
        }
        finally { settings.Close(); main.Close(); Locale.Apply(previous); }
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    [InlineData("hu")]
    public void AllStaticLocalizedLabelsResolveInEveryLanguage(string language)
    {
        var previous = Locale.Language;
        try
        {
            Locale.Apply(language);
            var project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../MovieScrap2000"));
            var viewFiles = Directory.GetFiles(Path.Combine(project, "Views"), "*.axaml");
            foreach (var file in viewFiles)
                foreach (Match resource in Regex.Matches(File.ReadAllText(file), @"\{DynamicResource (L[0-9A-F]{12})\}"))
                {
                    var key = resource.Groups[1].Value;
                    Assert.True(Avalonia.Application.Current!.Resources.TryGetResource(key, null, out var value), $"{Path.GetFileName(file)}: {key}");
                    Assert.False(string.IsNullOrWhiteSpace(value as string), $"{Path.GetFileName(file)}: {key}");
                }
        }
        finally { Locale.Apply(previous); }
    }
}
