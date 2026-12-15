using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MovieScrap2000;
using VideoScrap2000.Localization;
using VideoScrap2000.ViewModels;
using VideoScrap2000.Views;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class InterfaceLanguageTests
{
    [Theory]
    [InlineData("hu-HU", "hu", "hu-HU")]
    [InlineData("hu", "hu", "hu-HU")]
    [InlineData("hu_HU", "hu", "hu-HU")]
    [InlineData("es-ES", "es", "es-ES")]
    [InlineData("es_MX", "es", "es-ES")]
    [InlineData("fr-FR", "fr", "fr-FR")]
    [InlineData("fr-CA", "fr", "fr-FR")]
    [InlineData("pl-PL", "pl", "pl-PL")]
    [InlineData("pl", "pl", "pl-PL")]
    [InlineData("de-AT", "de", "de-DE")]
    [InlineData("sv-SE", "en", "en-US")]
    public void AutomaticInterfaceUsesSupportedClientLanguageAndFallsBackToEnglish(string client, string code, string culture)
    {
        Assert.Equal(code, LanguagePreferences.InterfaceLanguage(client));
        Assert.Equal(culture, LanguagePreferences.Resolve("System", clientCulture: client));
        Assert.Equal("en-US", LanguagePreferences.Resolve("en", clientCulture: client));
        Assert.Equal(culture, LanguagePreferences.Resolve(code, clientCulture: "en-US"));
        Assert.Equal(code, LanguagePreferences.FromIndex(LanguagePreferences.ToIndex(code)));
        Assert.Equal("hu-HU", LanguagePreferences.Resolve("hu", clientCulture: "en-US"));
        Assert.Equal("hu", LanguagePreferences.FromIndex(LanguagePreferences.ToIndex("hu")));
        Assert.Equal("hu-HU", LanguagePreferences.ResolveContent("System", "hu-HU"));
    }

    [AvaloniaFact]
    public void CanTranslateResourcesAndFormattedStatusesFromEverySupportedLanguage()
    {
        var previous = Locale.Language;
        try
        {
            var statuses = new Dictionary<string, string>
            {
                ["de"] = "42 Filme geladen.",
                ["en"] = "Loaded 42 movies.",
                ["hu"] = "42 film betöltve.",
                ["es"] = "Se han cargado 42 películas.",
                ["fr"] = "42 films chargés.",
                ["pl"] = "Wczytane filmy: 42."
            };
            foreach (var (language, expected) in statuses)
            {
                Locale.Apply(language);
                foreach (var source in statuses.Values)
                    Assert.Equal(expected, Locale.T(source));
            }
            Locale.Apply("hu");
            Assert.Equal("Beállítások", Locale.T("Settings"));
            Assert.Equal("Beállítások", Avalonia.Application.Current!.Resources[Locale.Key("Einstellungen")]);
            Assert.Equal("hu-HU", Locale.Culture.Name);
        }
        finally { Locale.Apply(previous); }
    }

    [Theory]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("pl")]
    public void TranslationCoversEveryKeyAndPreservesPlaceholders(string language)
    {
        var assembly = typeof(Locale).Assembly;
        Dictionary<string, string> Read(string language)
        {
            using var stream = assembly.GetManifestResourceStream($"VideoScrap2000.Localization.{language}.json")!;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        }
        var english = Read("en");
        var translated = Read(language);
        Assert.Equal(english.Keys.Order(), translated.Keys.Order());
        foreach (var (key, value) in english)
        {
            Assert.False(string.IsNullOrWhiteSpace(translated[key]), key);
            Assert.Equal(Regex.Matches(value, @"\{\d+\}").Select(match => match.Value).Order(),
                Regex.Matches(translated[key], @"\{\d+\}").Select(match => match.Value).Order());
        }
    }

    [AvaloniaTheory]
    [InlineData(3, "hu", "Magyar", "Beállítások", "Hely a nagy filmeknek.", "Hozzáadás dátuma", "Rendszer")]
    [InlineData(4, "es", "Español", "Ajustes", "Un lugar para grandes películas.", "Fecha de incorporación", "Sistema")]
    [InlineData(5, "fr", "Français", "Paramètres", "Une place pour les grands films.", "Date d’ajout", "Système")]
    [InlineData(6, "pl", "Polski", "Ustawienia", "Miejsce na wielkie kino.", "Data dodania", "Systemowy")]
    public async Task SettingsPreviewShowsLocalizedStaticLabelsAndFlagsAndCancelRestoresEnglish(
        int selectionIndex, string language, string languageName, string title, string emptyTitle, string dateAdded, string system)
    {
        var previous = Locale.Language;
        using var model = new MainViewModel(settings: new AppSettings { Language = "en" });
        var main = new MainWindow(model, initialize: false);
        var settings = new SettingsWindow(model);
        using var originalCursor = new Cursor(StandardCursorType.Arrow);
        settings.Cursor = originalCursor;
        main.Show(); settings.Show(main);
        try
        {
            var languages = settings.FindControl<ComboBox>("InterfaceLanguage")!;
            Assert.Equal(7, languages.Items.Count);
            for (var index = 1; index < languages.Items.Count; index++)
            {
                var row = Assert.IsType<StackPanel>(Assert.IsType<ComboBoxItem>(languages.Items[index]).Content);
                Assert.NotNull(Assert.IsType<Image>(row.Children[0]).Source);
            }
            languages.SelectedIndex = selectionIndex;
            Assert.NotSame(originalCursor, settings.Cursor);
            Assert.Equal("en", Locale.Language);
            await Dispatcher.Yield(DispatcherPriority.SystemIdle);
            Assert.Same(originalCursor, settings.Cursor);
            settings.UpdateLayout(); main.UpdateLayout();
            Assert.Equal(language, Locale.Language);
            Assert.Equal(emptyTitle, model.EmptyTitle);
            Assert.Equal(title, settings.Title);
            var labels = settings.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).OfType<string>().ToArray();
            Assert.DoesNotContain("Einstellungen", labels);
            var selected = Assert.IsType<StackPanel>(Assert.IsType<ComboBoxItem>(languages.SelectedItem).Content);
            Assert.Equal(languageName, Assert.Single(selected.Children.OfType<TextBlock>()).Text);
            Assert.Contains(main.GetVisualDescendants().OfType<Button>(), button => button.Content?.ToString() == title);
            foreach (var (window, name, expected) in new[] { ((Window)main, "MovieSort", dateAdded), ((Window)settings, "ThemeSelection", system) })
            {
                var selection = window.FindControl<ComboBox>(name)!;
                var label = Assert.IsType<TextBlock>(Assert.IsType<ComboBoxItem>(selection.SelectedItem).Content);
                Assert.Equal(expected, label.Text);
                Assert.NotNull(selection.SelectionBoxItemTemplate);
                Assert.Contains(selection.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == expected);
            }
            var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $"../../../../artifacts/{language}-ui"));
            Directory.CreateDirectory(artifacts);
            void Capture(Window window, string name)
            {
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(artifacts, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            Capture(settings, $"settings-{language}");
            Capture(main, $"main-{language}");
            var about = new AboutWindow();
            try
            {
                about.Show(main);
                Capture(about, $"about-{language}");
                var scroll = about.GetVisualDescendants().OfType<ScrollViewer>().First();
                scroll.ScrollToEnd();
                Capture(about, $"about-bottom-{language}");
            }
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
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("pl")]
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
