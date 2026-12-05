using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using MovieScrap2000;
using VideoScrap2000.Localization;

namespace VideoScrap2000.Views;

internal sealed record ScrapeLanguageChoice(string? Code, string Label, string SearchText)
{
    public override string ToString() => Label;
}

internal sealed class ScrapeLanguageChoices
{
    private static readonly Regex WordBreaks = new(@"[^\p{L}\p{N}-]+");
    private readonly ComboBox picker;
    private readonly TextBox filter;
    private readonly ScrapeLanguageChoice[] choices;
    private readonly List<string> recent;
    private bool updating;
    public string? SelectedCode { get; private set; }

    public ScrapeLanguageChoices(ComboBox picker, TextBox filter, string defaultLanguage, string? languageOverride,
        IEnumerable<string>? recentLanguages = null, Action<string>? remember = null, Action? changed = null)
    {
        this.picker = picker;
        this.filter = filter;
        recent = (recentLanguages ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        SelectedCode = languageOverride is null ? null : LanguagePreferences.ContentFromIndex(LanguagePreferences.ContentToIndex(languageOverride));
        if (SelectedCode == "System") SelectedCode = null;
        choices = new[] { new ScrapeLanguageChoice(null,
            Locale.T("Einstellung verwenden ({0})").Replace("{0}", defaultLanguage), "") }
            .Concat(LanguagePreferences.ContentLanguages.Where(code => code != "System").Select(code =>
            {
                var culture = CultureInfo.GetCultureInfo(code);
                return new ScrapeLanguageChoice(code, culture.NativeName + " (" + code + ")",
                    culture.NativeName + " " + culture.DisplayName + " " + culture.EnglishName + " " + code);
            })).ToArray();
        Refresh();
        filter.TextChanged += (_, _) =>
        {
            Refresh();
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (updating || picker.SelectedItem is not ScrapeLanguageChoice choice || choice.Code == SelectedCode) return;
            SelectedCode = choice.Code;
            if (SelectedCode is { } code)
            {
                recent.Remove(code); recent.Insert(0, code);
                if (recent.Count > 5) recent.RemoveAt(recent.Count - 1);
                remember?.Invoke(code);
            }
            Refresh();
            changed?.Invoke();
        };
    }

    private void Refresh()
    {
        updating = true;
        try
        {
            var query = filter.Text?.Trim() ?? "";
            var terms = WordBreaks.Split(query).Where(term => term.Length > 0).ToArray();
            var visible = choices.Where(choice => choice.Code is null || choice.Code == SelectedCode || Matches(choice.SearchText, terms))
                .OrderBy(choice =>
                {
                    if (choice.Code is null) return -1;
                    var index = recent.IndexOf(choice.Code);
                    return index >= 0 ? index : int.MaxValue;
                })
                .ThenBy(choice => choice.Label, StringComparer.Create(Locale.Culture, true))
                .Select(choice => choice.Code is not null && choice.Code == SelectedCode && !Matches(choice.SearchText, terms)
                    ? choice with { Label = Locale.T("Ausgewählt: {0}").Replace("{0}", choice.Label) } : choice).ToArray();
            picker.ItemsSource = visible;
            picker.SelectedItem = visible.Single(choice => choice.Code == SelectedCode);
        }
        finally { updating = false; }
    }

    private static bool Matches(string text, string[] terms)
    {
        var words = WordBreaks.Split(text);
        return terms.All(term => words.Any(word => word.StartsWith(term, StringComparison.CurrentCultureIgnoreCase)));
    }
}
