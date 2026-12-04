using System.Globalization;
using System.Text.RegularExpressions;

namespace MovieScrap2000;

public sealed record ParsedMovieName(string Title, int? Year);

public static class MovieNameParser
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Technical = @"(?:\d{3,4}[pi]|[248]k|uhd|fhd|hdr10\+?|hdr|dolby[ ._-]?vision|dovi|hlg"
        + @"|web[ ._-]?(?:dl|rip)|blu[ ._-]?ray|bd[ ._-]?rip|brrip|dvd[ ._-]?rip|hdtv|remux"
        + @"|[xh][ ._-]?26[45]|hevc|avc|av1|(?:8|10|12)[ ._-]?bit"
        + @"|dts(?:[ ._-]?hd(?:[ ._-]?ma)?|[ ._-]?x)?|(?:e[ ._-]?)?ac[ ._-]?3"
        + @"|ddp?(?:[ ._-]?[257]\.[01])?|aac|flac|true[ ._-]?hd|(?:dolby[ ._-]?)?atmos|[257]\.[01])";
    private const string Edition = @"(?:(?:director['’]?s|final|extended|theatrical|unrated)[ ._-]?cut"
        + @"|(?:extended|theatrical|unrated|special|collector['’]?s|limited|anniversary)[ ._-]?(?:edition|version)"
        + @"|criterion[ ._-]?collection|remaster(?:ed)?|extended|unrated|edition)";
    private const string Tags = Technical + "|" + Edition + @"|german|english|deutsch|eng|ger|dl|dual(?:[ ._-]?audio)?|multi|dubbed|subbed|proper|repack";
    private const string BracketPattern = @"\((?>[^()]|\((?<round>)|\)(?<-round>))*(?(round)(?!))\)|\[(?>[^\[\]]|\[(?<square>)|\](?<-square>))*(?(square)(?!))\]";
    private static readonly Regex BracketBlocks = new(@"[._]*(?<block>" + BracketPattern + @")[._]*");
    private static readonly Regex FolderSearchBlocks = new(BracketPattern + @"|\{(?>[^{}]|\{(?<brace>)|\}(?<-brace>))*(?(brace)(?!))\}");
    private static readonly Regex BracketsOrSeparators = new(BracketPattern + @"|(?<!\p{L})(?:\p{L}\.){2,}\p{L}\.?(?!\p{L})|(?<=[\p{L}\p{N}])[._]+(?=[\p{L}\p{N}])");
    private static readonly Regex MetadataBlock = new($@"^(?:{Tags})(?:[ ._+/-]+(?:{Tags}))*$|^(?:release[ ._-]?group[ :_-]+[\w.-]+|yify|yts|rarbg|eztv)$", IgnoreCase);
    private static readonly Regex MetadataSuffix = new($@"(?:^|[ ._-]+)(?<tags>(?:{Tags})(?:[ ._+/-]+(?:{Tags}))*)(?:-[a-z][a-z0-9]*)?$", IgnoreCase);
    private static readonly Regex StrongTag = new($@"(?<!\w){Technical}(?!\w)", IgnoreCase);
    private static readonly Regex TrailingYear = new(@"(?:^|[ ._-]+)(?<year>\d{4})$");
    private static readonly Regex TitleYearPrefix = new(@"(?:^|[ ._-])(?:of|in|from|since|von|im|seit|jahr|year)$", IgnoreCase);
    private static readonly Regex GenericFolder = new(@"^(?:movies?|filme?|videos?|media|medien|library|bibliothek|downloads?|new folder|neuer ordner|(?:cd|dis[ck])[ ._-]*\d+)$", IgnoreCase);

    public static ParsedMovieName ParseSearchTitle(string title, bool extractYear = true) => ParseName(title, releaseName: false, extractYear);

    public static string SearchTitleFromFolder(string folderPath)
    {
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
        return ParseName(FolderSearchBlocks.Replace(folder, " "), releaseName: true).Title;
    }

    public static ParsedMovieName InferFromPath(string videoPath)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(videoPath)) ?? "";
        var fromFolder = ParseName(folder, releaseName: true);
        if (!fromFolder.Title.Any(char.IsLetterOrDigit) || GenericFolder.IsMatch(fromFolder.Title))
            return Parse(videoPath);
        if (fromFolder.Year.HasValue) return fromFolder;

        var fromFile = Parse(videoPath);
        return string.Equals(fromFolder.Title, fromFile.Title, StringComparison.OrdinalIgnoreCase)
            ? fromFolder with { Year = fromFile.Year }
            : fromFolder;
    }

    public static ParsedMovieName Parse(string fileName)
    {
        // Only remove real video extensions; a release name may end in .x264-GROUP.
        var name = Path.GetFileName(fileName);
        if (MovieManager.VideoExtensions.Contains(Path.GetExtension(name).ToLowerInvariant())) name = Path.GetFileNameWithoutExtension(name);
        var parsed = ParseName(name, releaseName: true);
        return parsed.Title.Any(char.IsLetterOrDigit) ? parsed : new(name.Trim(), null);
    }

    private static ParsedMovieName ParseName(string name, bool releaseName, bool extractYear = true)
    {
        var yearBlock = extractYear ? BracketBlocks.Matches(name).LastOrDefault(block => ReadYear(BlockContent(block)) is not null) : null;
        var year = yearBlock is null ? null : ReadYear(BlockContent(yearBlock));
        var title = BracketBlocks.Replace(name, block =>
        {
            if (block.Index == yearBlock?.Index) return " ";
            var tags = Regex.Replace(BlockContent(block), @"[()\[\]]+", " ").Trim();
            return MetadataBlock.IsMatch(tags) ? " " : block.Value;
        });
        title = Regex.Replace(title, @"\s+", " ").Trim();
        if (!releaseName) return new(title, year);

        var separators = BracketsOrSeparators.Matches(title).Where(match => match.Value[0] is '.' or '_').ToArray();
        var separated = separators.Length > 1 || separators.Any(separator => separator.Value.Contains('_'));
        var suffix = MetadataSuffix.Match(title);
        var technical = suffix.Success && StrongTag.IsMatch(suffix.Groups["tags"].Value);
        if (suffix.Success && (technical || separated || MetadataBlock.IsMatch(title)
            || title.AsSpan(suffix.Index).StartsWith(" - ")))
            title = title[..suffix.Index].TrimEnd();

        var trailingYear = TrailingYear.Match(title);
        var dated = trailingYear.Success && trailingYear.Index > 0 && (technical || title[trailingYear.Index] is '.' or '_');
        // A bare year needs release-name context and may still belong to the title.
        if (year is null && dated && ReadYear(trailingYear.Groups["year"].Value) is { } inferredYear
            && !TitleYearPrefix.IsMatch(title[..trailingYear.Index]))
        {
            year = inferredYear;
            title = title[..trailingYear.Index];
        }

        if (separated || technical || dated)
            title = BracketsOrSeparators.Replace(title, match => match.Value[0] is '.' or '_' ? " " : match.Value);
        if ((separated || technical) && (title == title.ToLowerInvariant() || title == title.ToUpperInvariant()))
            title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(title.ToLowerInvariant());
        return new(title, year);
    }

    private static string BlockContent(Match block) => block.Groups["block"].Value[1..^1].Trim();

    private static int? ReadYear(string text) => text.Length == 4
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
        && year >= 1888 && year <= DateTime.UtcNow.Year + 1 ? year : null;
}
