<p align="center">
  <img src="branding/screenshots/banner.png" width="900" alt="VideoScrap 2000" />
</p>

VideoScrap 2000 is a desktop library manager for movies and TV shows on Windows, Linux, and macOS. Browse your collection, find metadata and artwork, and save the results as NFO and image files beside your videos. It works with local folders and mounted network shares.

<p align="center">
<img src="branding/screenshots/screenshot1_2.png" width="724" alt="Movie Mainform Actors" />
<img src="branding/screenshots/screenshot1_1.png" width="724" alt="Movie Plot KI" />
<img src="branding/screenshots/screenshot2.png" width="724" alt="TV Series Mainform" />
</p>

## Features

- **Movies and TV shows:** manage films, seasons and episodes in separate libraries.
- **Metadata and cast:** find details with TMDB and edit descriptions, ratings, genres and cast.
- **Artwork:** download posters, fanart, logos, banners and episode stills from TMDB, Fanart.tv and TVmaze.
- **Kodi support:** save NFOs and artwork beside your videos, with backups of replaced files.
- **AI-assisted plot outlines:** prepare a prompt for ChatGPT or another AI service, then paste the summary back into the app.
- **Your language and style:** English/German interface, independent metadata and artwork languages, light/dark themes and optional fanart backgrounds.
- **Everyday browsing:** poster thumbnails, star ratings, search, sorting and automatic technical media details.

## Get started

#### Windows: Microsoft Store

<a href="https://apps.microsoft.com/detail/9PN55GQL544H">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg"
       alt="Get it from Microsoft" width="200">
</a>

#### Snap: Ubuntu and other distributions with Snap support

<a href="https://snapcraft.io/videoscrap2000">
  <img src="branding/snap-store-black.svg"
       alt="Get it from the Snap Store" width="200">
</a>

#### Flatpak: Linux Mint and other distributions with Flatpak support

<a href="https://flathub.org/apps/de.gruetze_software.VideoScrap2000">
  <img src="https://dl.flathub.org/assets/badges/flathub-badge-en.svg"
       alt="Get it on Flathub" width="200">
</a>

#### Apple macOS: Mac App Store

Awaiting approval. In the meantime, download a package from the [latest release](https://github.com/gruetze-software/VideoScrap2000/releases/latest).

[Other Downloads](https://github.com/gruetze-software/VideoScrap2000/releases/latest#downloads)

1. Install the Windows app from the **Microsoft Store**, the Snap from the **Snap Store**, or the Flatpak from **Flathub**. For other Linux packages and macOS, choose your operating system and architecture in **GitHub Releases**. On Linux Mint, Ubuntu or Debian, the **DEB** package is also available. On macOS, open the signed and notarized **DMG** and drag the app into **Applications**. For archives, choose **self-contained** to include .NET 10, or **framework-dependent** if .NET 10 is already installed.
2. Open **Settings** and choose your movie and TV folders. Use one subfolder per movie or show; TV shows may contain season folders.
3. Select **Scan library**, find metadata, review the results and choose **Save changes**.

Works with local folders and mounted NAS shares. GitHub Releases offers Linux and macOS packages for x64 and ARM64.

Want to explore first? Open **Settings → Demo mode → Open demo mode** for a separate fictional collection. [Demo details](docs/demo-assets.md).

## Kodi support

Metadata and artwork are saved locally as movie NFOs, `tvshow.nfo`, episode NFOs and image files. In Kodi, scan for new items or use **Information → Refresh** to reread changes to existing entries. VideoScrap 2000 does not modify Kodi's database directly.

[Read the Kodi guide](docs/kodi.md).

## Metadata and artwork sources

[<img src="branding/providers/tmdb.svg" alt="TMDB" width="104" />](https://www.themoviedb.org/) &nbsp; [<img src="branding/providers/fanart-tv.svg" alt="Fanart.tv artwork" width="128" height="28" />](https://fanart.tv/)

[TMDB](https://www.themoviedb.org/) provides metadata and artwork, [Fanart.tv](https://fanart.tv/) adds artwork, and [TVmaze](https://www.tvmaze.com/) supplies fallback episode images ([CC BY-SA](https://www.tvmaze.com/api#licensing)). Release builds include the Fanart.tv project key.

Metadata and images follow your client language by default, with separate overrides in Settings. Availability varies by title. [Language details](docs/languages.md).

Version 1.4 adds optional TheTVDB support for TV shows, simple source switches and refreshed media details. No personal API keys are required. [Scraper setup](docs/scrapers.md).

> This product uses the TMDB API but is not endorsed or certified by TMDB.

## Build from source

Requires the .NET 10 SDK.

```powershell
dotnet run --project MovieScrap2000/MovieScrap2000.csproj
```

[Build, test and release instructions](docs/development.md).

Enjoy VideoScrap 2000? [Buy me a small coffee on Ko-fi](https://ko-fi.com/gruetzesoftware) to support its development. Thank you!

<a href="https://ko-fi.com/gruetzesoftware"><img src="branding/ko-fi-badge.png" alt="Support VideoScrap 2000 on Ko-fi" height="36"></a>

[MIT license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [Grütze-Software](https://github.com/gruetze-software)
