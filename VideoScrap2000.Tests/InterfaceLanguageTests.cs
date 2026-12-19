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
    [InlineData("es-CL", "es", "es-ES")]
    [InlineData("es-419", "es", "es-ES")]
    [InlineData("es-AR", "es-AR", "es-AR")]
    [InlineData("es_AR", "es-AR", "es-AR")]
    [InlineData("en-AR", "en", "en-US")]
    [InlineData("fr-FR", "fr", "fr-FR")]
    [InlineData("fr-CA", "fr", "fr-FR")]
    [InlineData("pl-PL", "pl", "pl-PL")]
    [InlineData("pl", "pl", "pl-PL")]
    [InlineData("ru-RU", "ru", "ru-RU")]
    [InlineData("ru_KZ", "ru", "ru-RU")]
    [InlineData("zh-CN", "zh", "zh-CN")]
    [InlineData("zh-SG", "zh", "zh-CN")]
    [InlineData("zh-Hans", "zh", "zh-CN")]
    [InlineData("zh-Hans-HK", "zh", "zh-CN")]
    [InlineData("zh", "zh", "zh-CN")]
    [InlineData("zh-TW", "en", "en-US")]
    [InlineData("zh-HK", "en", "en-US")]
    [InlineData("zh_Hant_CN", "en", "en-US")]
    [InlineData("zh-CHT", "en", "en-US")]
    [InlineData("hi-IN", "hi", "hi-IN")]
    [InlineData("hi_IN", "hi", "hi-IN")]
    [InlineData("it-IT", "it", "it-IT")]
    [InlineData("it-CH", "it", "it-IT")]
    [InlineData("ja-JP", "ja", "ja-JP")]
    [InlineData("ja", "ja", "ja-JP")]
    [InlineData("en-IN", "en", "en-US")]
    [InlineData("mr-IN", "en", "en-US")]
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
                ["pl"] = "Wczytane filmy: 42.",
                ["ru"] = "Загружено фильмов: 42.",
                ["zh"] = "已加载 42 部电影。",
                ["hi"] = "कुल 42 फ़िल्में लोड हुईं।",
                ["it"] = "Caricati 42 film.",
                ["ja"] = "映画を 42 本読み込みました。"
            };
            foreach (var (language, expected) in statuses)
            {
                Locale.Apply(language);
                foreach (var source in statuses.Values)
                    Assert.Equal(expected, Locale.T(source));
            }
            Locale.Apply("es-AR");
            Assert.Equal("Ajustes", Locale.T("Settings"));
            Assert.Equal("es-AR", Locale.Culture.Name);
            Assert.Equal("es-AR", System.Globalization.CultureInfo.CurrentCulture.Name);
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
    [InlineData("ru")]
    [InlineData("zh")]
    [InlineData("hi")]
    [InlineData("it")]
    [InlineData("ja")]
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
    [InlineData("hu", "Magyar", "Beállítások", "Hely a nagy filmeknek.", "Hozzáadás dátuma", "Rendszer")]
    [InlineData("es", "Español", "Ajustes", "Un lugar para grandes películas.", "Fecha de incorporación", "Sistema")]
    [InlineData("fr", "Français", "Paramètres", "Une place pour les grands films.", "Date d’ajout", "Système")]
    [InlineData("pl", "Polski", "Ustawienia", "Miejsce na wielkie kino.", "Data dodania", "Systemowy")]
    [InlineData("ru", "Русский", "Настройки", "Место для отличного кино.", "Дата добавления", "Системная")]
    [InlineData("zh", "简体中文", "设置", "为精彩电影留一席之地。", "收录日期", "跟随系统")]
    [InlineData("hi", "हिन्दी", "सेटिंग्स", "बेहतरीन फ़िल्मों के लिए जगह।", "जोड़ने की तारीख", "सिस्टम के अनुसार")]
    [InlineData("es-AR", "Español (Argentina)", "Ajustes", "Un lugar para grandes películas.", "Fecha de incorporación", "Sistema")]
    [InlineData("it", "Italiano", "Impostazioni", "Uno spazio per i grandi film.", "Data di aggiunta", "Sistema")]
    [InlineData("ja", "日本語", "設定", "名作映画のための場所。", "追加日", "システムに従う")]
    public async Task SettingsPreviewShowsLocalizedStaticLabelsAndFlagsAndCancelRestoresEnglish(
        string language, string languageName, string title, string emptyTitle, string dateAdded, string system)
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
            Assert.Equal(13, languages.Items.Count);
            var languageNames = new List<string?>();
            for (var index = 1; index < languages.Items.Count; index++)
            {
                var row = Assert.IsType<StackPanel>(Assert.IsType<ComboBoxItem>(languages.Items[index]).Content);
                Assert.NotNull(Assert.IsType<Image>(row.Children[0]).Source);
                languageNames.Add(Assert.IsType<TextBlock>(row.Children[1]).Text);
            }
            Assert.Equal(new[] { "English", "Deutsch", "Español", "Español (Argentina)", "Français", "Italiano", "Magyar",
                "Polski", "Русский", "हिन्दी", "日本語", "简体中文" }, languageNames);
            languages.SelectedIndex = LanguagePreferences.ToIndex(language);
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
            Assert.Contains(main.GetVisualDescendants().OfType<Button>(), button => button.Content?.ToString() == Locale.T("Info"));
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
                Assert.Equal(string.Format(Locale.T("Version {0} · Build {1}"), model.Version, BuildInfo.Number),
                    about.FindControl<TextBlock>("VersionText")!.Text);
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
    [InlineData("ru")]
    [InlineData("zh")]
    [InlineData("hi")]
    [InlineData("es-AR")]
    [InlineData("it")]
    [InlineData("ja")]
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

    [AvaloniaFact]
    public void HindiReorderedPlaceholdersPreserveCompletedAndTotalCounts()
    {
        var previous = Locale.Language;
        try
        {
            Locale.Apply("hi");
            var status = Locale.T("3 von 7 Ordnern geprüft · 2 Fehler");
            Assert.Equal("7 में से 3 फ़ोल्डर जाँचे · 2 त्रुटियाँ", status);
            Locale.Apply("en");
            Assert.Equal("3 of 7 folders checked · 2 errors", Locale.T(status));
            Assert.Equal("zh-CN", LanguagePreferences.Resolve("zh", clientCulture: "zh-TW"));
            Assert.Equal("hi-IN", LanguagePreferences.ResolveContent("System", "hi-IN"));
            Assert.Equal("en-IN", LanguagePreferences.ResolveContent("System", "en-IN"));
            Assert.Equal("zh-TW", LanguagePreferences.ResolveContent("System", "zh-TW"));
        }
        finally { Locale.Apply(previous); }
    }
}
