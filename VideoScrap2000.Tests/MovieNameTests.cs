using System.Net;
using System.Text;
using MovieScrap2000;
using MovieScrap2000.TMDbScraper;
using Xunit;

namespace VideoScrap2000.Tests;
public class MovieNameTests
{
    [Theory]
    [InlineData("Blade Runner 2049 (2017) (Final Cut)", "Blade Runner 2049", 2017)]
    [InlineData("The End of Oak Street (Edition (Deutsch)) (1080p)", "The End of Oak Street", null)]
    [InlineData("Avatar (2009) [4K] [HDR]", "Avatar", 2009)]
    [InlineData("Gladiator (2000) (1080p) [German]", "Gladiator", 2000)]
    [InlineData("Alien [1979] [Remastered]", "Alien", 1979)]
    [InlineData("1917 (2019)", "1917", 2019)]
    [InlineData("2012 (2009)", "2012", 2009)]
    [InlineData("2001: A Space Odyssey (1968)", "2001: A Space Odyssey", 1968)]
    [InlineData("Mission Impossible (Dead Reckoning) (2023)", "Mission Impossible (Dead Reckoning)", 2023)]
    [InlineData("Title (1984) [2020]", "Title (1984)", 2020)]
    [InlineData("Alien [1979] [DTS-HD MA] [Dolby Vision] [Release Group: Example]", "Alien", 1979)]
    [InlineData("Fiction [2150]", "Fiction [2150]", null)]
    [InlineData("Film [Part II] (2019) [Extended Edition]", "Film [Part II]", 2019)]
    public void SearchRemovesRecognizedTagsAndPreservesTitleContent(string input, string title, int? year)
    {
        var result = MovieNameParser.ParseSearchTitle(input);
        Assert.Equal(title, result.Title);
        Assert.Equal(year, result.Year);
    }

    [Theory]
    [InlineData("horse.girl.2020.german.webrip.x264-sov", "Horse Girl", 2020)]
    [InlineData("horse.girl.2020.german.webrip.x264-sov.mkv", "Horse Girl", 2020)]
    [InlineData("The.Matrix.1999.1080p.BluRay.x264.mkv", "The Matrix", 1999)]
    [InlineData("1917.2019.German.1080p.mkv", "1917", 2019)]
    [InlineData("2001.A.Space.Odyssey.1968.BluRay.mkv", "2001 A Space Odyssey", 1968)]
    [InlineData("Blade Runner 2049 (2017).mkv", "Blade Runner 2049", 2017)]
    [InlineData("Blade.Runner.1982.2160p.BluRay.x265", "Blade Runner", 1982)]
    [InlineData("Alien_1979_2160p_HDR10+_HEVC-Group.mkv", "Alien", 1979)]
    [InlineData("S.W.A.T. (2003) [4K].mkv", "S.W.A.T.", 2003)]
    [InlineData("Alien.[1979].[Remastered].mkv", "Alien", 1979)]
    [InlineData("Alien.1979.[4K].mkv", "Alien", 1979)]
    [InlineData("Alien.1979.2160p.DDP5.1.Atmos-GROUP.mkv", "Alien", 1979)]
    public void ParsesReleaseNamesWithoutLosingNumericTitles(string file, string title, int year)
    {
        var result = MovieNameParser.Parse(file);
        Assert.Equal(title, result.Title); Assert.Equal(year, result.Year);
    }
    [Theory]
    [InlineData("horse.girl.german.webrip.x264-sov.mkv", "Horse Girl")]
    [InlineData("1917.mkv", "1917")]
    [InlineData("German Lessons.mkv", "German Lessons")]
    [InlineData("Wonder Woman 1984 [4K].mkv", "Wonder Woman 1984")]
    [InlineData("Class.of.1984.1080p.mkv", "Class of 1984")]
    [InlineData("Mr. & Mrs. Smith.mkv", "Mr. & Mrs. Smith")]
    [InlineData("Alien - Director's Cut.mkv", "Alien")]
    public void LeavesYearUnknownWhenItCannotBeInferred(string file, string title)
    {
        var result = MovieNameParser.Parse(file);
        Assert.Equal(title, result.Title); Assert.Null(result.Year);
    }
    [Theory]
    [InlineData("Avatar (2009)", "movie.mkv", "Avatar", 2009)]
    [InlineData("Filme", "Alien (1979).mkv", "Alien", 1979)]
    [InlineData("4K [HDR]", "Alien (1979).mkv", "Alien", 1979)]
    [InlineData("", "Alien (1979).mkv", "Alien", 1979)]
    [InlineData("1917", "movie.mkv", "1917", null)]
    [InlineData("Alien", "Alien.1979.BluRay.mkv", "Alien", 1979)]
    [InlineData("Avatar", "Alien.1979.BluRay.mkv", "Avatar", null)]
    public void PrefersMovieFolderAndFallsBackToFile(string folder, string file, string title, int? year)
    {
        var result = MovieNameParser.InferFromPath(Path.Combine(folder, file));
        Assert.Equal(new ParsedMovieName(title, year), result);
    }

    [Fact]
    public void SearchWithSeparateYearKeepsYearInTitle()
    {
        Assert.Equal(new ParsedMovieName("Title (1984)", null), MovieNameParser.ParseSearchTitle("Title (1984)", extractYear: false));
    }

    [Theory]
    [InlineData("Lucy (2014) [1080p]", "Lucy")]
    [InlineData("The Thing (Das Ding) [Edition] {Extra}", "The Thing")]
    [InlineData("Example (outer (inner)) [outer [inner]] {outer {inner}}", "Example")]
    [InlineData("Before (ignored) After", "Before After")]
    [InlineData("Movies", "Movies")]
    [InlineData("1917 (2019)", "1917")]
    [InlineData("(2014) [1080p]", "")]
    public void SearchUsesFolderNameWithoutAnyBracketContents(string folder, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), folder) + Path.DirectorySeparatorChar;
        Assert.Equal(expected, MovieNameParser.SearchTitleFromFolder(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SearchUsesYearAndRetriesOnlyWhenNoResultsMatch(bool yearMatches)
    {
        using var handler = new SearchHandler(yearMatches);
        using var scraper = new TMDbScraperManager(new HttpClient(handler));
        var results = await scraper.SearchMoviesAsync("Horse Girl", TestContext.Current.CancellationToken, 2020, "en-US");
        Assert.Single(results);
        Assert.Equal(yearMatches ? 1 : 2, handler.Requests.Count);
        Assert.Contains("&year=2020", handler.Requests[0]);
        if (!yearMatches) Assert.DoesNotContain("year=", handler.Requests[1]);
        Assert.All(handler.Requests, query =>
        {
            Assert.Contains("query=Horse%20Girl", query);
            Assert.Contains("language=en-US", query);
        });
    }
    private sealed class SearchHandler(bool yearMatches) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!.Query);
            var result = yearMatches || Requests.Count > 1 ? "{\"results\":[{\"id\":1}]}" : "{\"results\":[]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(result, Encoding.UTF8, "application/json") });
        }
    }
    [Fact]
    public async Task SearchWithoutYearKeepsMoviesWithUnknownReleaseDates()
    {
        using var handler = new UnknownDatesHandler();
        using var scraper = new TMDbScraperManager(new HttpClient(handler));
        var results = await scraper.SearchMoviesAsync("Example", TestContext.Current.CancellationToken);
        Assert.Equal(4, results.Count);
        Assert.Equal(2020, results[0].ReleaseDate!.Value.Year);
        Assert.All(results.Skip(1), movie => Assert.Null(movie.ReleaseDate));
        Assert.DoesNotContain("year=", handler.Request!.Query);
    }
    private sealed class UnknownDatesHandler : HttpMessageHandler
    {
        public Uri? Request { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Request = request.RequestUri;
            const string json = "{\"results\":[{\"id\":1,\"release_date\":\"2020-04-03\"},{\"id\":2,\"release_date\":\"\"},{\"id\":3,\"release_date\":null},{\"id\":4}]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
