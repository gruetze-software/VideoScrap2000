using Avalonia.Headless.XUnit;
using MovieScrap2000;
using VideoScrap2000.Localization;
using Xunit;

namespace VideoScrap2000.Tests;

public sealed class SettingsRefreshTests
{
    [AvaloniaFact]
    public async Task ApplyingSettingsRefreshesMovieLabelsOnlyWhenTheLanguageChanges()
    {
        var root = Path.Combine(Path.GetTempPath(), "VideoScrap2000-Settings-Test-" + Guid.NewGuid().ToString("N"));
        var previousLanguage = Locale.IsEnglish ? "en" : "de";
        try
        {
            using var model = VideoScrap2000.DemoLibrary.CreateModel(root);
            await model.InitializeAsync();
            var movie = model.Movies[0];
            var labelChanges = 0;
            movie.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MovieViewModel.MetadataStatus)) labelChanges++;
            };

            var language = model.LanguageIndex;
            model.ApplySettings(model.MovieFolders, model.SeriesFolders, model.ThemeIndex, language);
            Assert.Equal(0, labelChanges);

            model.ApplySettings(model.MovieFolders, model.SeriesFolders, model.ThemeIndex, language == 1 ? 2 : 1);
            Assert.Equal(1, labelChanges);
        }
        finally
        {
            Locale.Apply(previousLanguage);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
