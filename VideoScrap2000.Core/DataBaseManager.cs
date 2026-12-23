using Microsoft.Data.Sqlite;

using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace MovieScrap2000
{
  public class DatabaseManager
  {
    private readonly string _databasePath;
    private readonly string _connectionString;
    private static readonly SemaphoreSlim AsyncDbLock = new SemaphoreSlim(1, 1);
    private const int SchemaVersion = 3;

    // Konstruktor: Definiert den Pfad und den Connection String
    public DatabaseManager(string dbFileName = "MovieScrap2000_Cache.sqlite")
    {
      // Speichere die Datenbankdatei im Anwendungsordner
      _databasePath = Path.Combine(Utils.GetOptionsPath(), dbFileName);

      // Connection String für SQLite
      _connectionString = new SqliteConnectionStringBuilder { DataSource = _databasePath, ForeignKeys = true }.ToString();
    }

    // Öffentliche Methode zum Initialisieren der Datenbank
    public async Task InitializeDatabaseAsync()
    {
      Trace.WriteLine("[Database] Initializing cache.");
      string creationSql = GetCreationSQL();
      await ExecuteAsync(async connection =>
      {
        using (var command = connection.CreateCommand())
        {
          command.CommandText = creationSql;
          await command.ExecuteNonQueryAsync();
        }
        using (var command = connection.CreateCommand())
        {
          command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Movie') WHERE name='NfoCreatedAtUtc';";
          if (Convert.ToInt64(await command.ExecuteScalarAsync()) == 0)
          {
            command.CommandText = "ALTER TABLE Movie ADD COLUMN NfoCreatedAtUtc TEXT;";
            await command.ExecuteNonQueryAsync();
          }
        }
        await MigrateMovieIdentityAsync(connection);
        using (var command = connection.CreateCommand())
        {
          command.CommandText = $"PRAGMA user_version={SchemaVersion};";
          await command.ExecuteNonQueryAsync();
        }
      });
      Trace.WriteLine($"[Database] Cache ready; schema {SchemaVersion}.");
    }

    private async Task MigrateMovieIdentityAsync(SqliteConnection connection)
    {
      using var check = connection.CreateCommand();
      check.CommandText = @"SELECT EXISTS(SELECT 1 FROM pragma_index_list('Movie') i
        WHERE i.""unique"" = 1 AND (SELECT COUNT(*) FROM pragma_index_info(i.name)) = 1
        AND EXISTS(SELECT 1 FROM pragma_index_info(i.name) WHERE name = 'ImdbId'));";
      var needsMigration = Convert.ToInt64(await check.ExecuteScalarAsync()) != 0;
      if (needsMigration)
      {
        // SQLite cannot drop an inline UNIQUE constraint. Rebuild the parent
        // table atomically, preserving IDs and all child rows/cache entries.
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=OFF;";
        await command.ExecuteNonQueryAsync();
        try
        {
          using var transaction = connection.BeginTransaction();
          command.Transaction = transaction;
          var movieSchema = System.Text.RegularExpressions.Regex.Match(GetCreationSQL(),
            @"CREATE TABLE IF NOT EXISTS Movie \([\s\S]*?\n\);").Value;
          if (movieSchema.Length == 0) throw new InvalidOperationException("Movie schema missing.");
          command.CommandText = movieSchema.Replace("IF NOT EXISTS Movie", "Movie_new") + @"
            INSERT INTO Movie_new SELECT * FROM Movie;
            DROP TABLE Movie;
            ALTER TABLE Movie_new RENAME TO Movie;";
          await command.ExecuteNonQueryAsync();
          command.CommandText = "PRAGMA foreign_key_check;";
          using (var reader = await command.ExecuteReaderAsync())
            if (await reader.ReadAsync()) throw new InvalidOperationException("Movie migration failed its relationship check.");
          command.CommandText = $"PRAGMA user_version={SchemaVersion};";
          await command.ExecuteNonQueryAsync();
          transaction.Commit();
        }
        finally
        {
          command.Transaction = null;
          command.CommandText = "PRAGMA foreign_keys=ON;";
          await command.ExecuteNonQueryAsync();
        }
      }
    }

    /// <summary>
    /// Führt eine DB-Operation ohne Rückgabe aus (z.B. INSERT, UPDATE, DELETE).
    /// </summary>
    /// <param name="action">Der Code, der mit der geöffneten Verbindung ausgeführt werden soll.</param>
    /// <returns>Task</returns>
    public async Task ExecuteAsync(Func<SqliteConnection, Task> action, CancellationToken token = default)
    {
      await AsyncDbLock.WaitAsync(token); // Wartet asynchron auf das Lock

      try
      {
        using (var connection = new SqliteConnection(_connectionString))
        {
          await connection.OpenAsync(token);
          await action(connection);
        }
      }
      finally
      {
        AsyncDbLock.Release(); // Gibt das Lock frei
      }
    }

    /// <summary>
    /// Führt eine komplexe DB-Logik mit Rückgabe aus. Verwendung: Transaktionen oder komplexes 
    /// Lesen/Schreiben, das ein Ergebnis (z.B. eine Tupel oder ein Detailobjekt) liefert.
    /// </summary>
    /// <typeparam name="T">Der Typ</typeparam>
    /// <param name="executionLogic">Der Code, der mit der geöffneten Verbindung ausgeführt werden soll.</param>
    /// <returns>Task<typeparamref name="T"/></returns>
    public async Task<T> ExecuteAsync<T>(Func<SqliteConnection, Task<T>> executionLogic, CancellationToken token = default)
    {
      await AsyncDbLock.WaitAsync(token); // Erwerbe asynchron das Lock

      try
      {
        using (var connection = new SqliteConnection(_connectionString))
        {
          await connection.OpenAsync(token);

          // Führe die gesamte komplexe Abruflotik aus (beide Abfragen)
          return await executionLogic(connection);
        }
      }
      finally
      {
        AsyncDbLock.Release(); // Gib das Lock frei
      }
    }

    /// <summary>
    /// Spezialisiert auf Operationen, die einen einzelnen Wert zurückgeben (Skalar). Abfragen wie COUNT, MAX, 
    /// oder das Abrufen einer einzelnen ID.
    /// </summary>
    /// <typeparam name="T">Der Typ</typeparam>
    /// <param name="query">Der Code, der mit der geöffneten Verbindung ausgeführt werden soll.</param>
    /// <returns>Task<typeparamref name="T"/></returns>
    public async Task<T> ExecuteScalarAsync<T>(Func<SqliteConnection, Task<T>> query)
    {
      await AsyncDbLock.WaitAsync(); // Warte auf das asynchrone Lock

      try
      {
        using (var connection = new SqliteConnection(_connectionString))
        {
          await connection.OpenAsync();

          // Führe die externe Logik aus (ExecuteScalarAsync) und warte darauf
          return await query(connection);
        }
      }
      finally
      {
        AsyncDbLock.Release(); // Gib das Lock frei
      }
    }

    /// <summary>
    /// Spezialisiert auf Operationen, die mehrere Datensätze zurückgeben. Abfragen, die Listen von Objekten 
    /// (List<Actor>, List<MovieViewModel>) füllen.
    /// </summary>
    /// <typeparam name="T">Der Typ</typeparam>
    /// <param name="queryAction">Der Code, der mit der geöffneten Verbindung ausgeführt werden soll.</param>
    /// <returns>Task<typeparamref name="T"/></returns>
    public async Task<T> ExecuteReaderAsync<T>(Func<SqliteConnection, Task<T>> queryAction)
    {
      await AsyncDbLock.WaitAsync();

      try
      {
        using (var connection = new SqliteConnection(_connectionString))
        {
          await connection.OpenAsync();

          // Führt die Logik aus, die den Reader erstellt und verarbeitet
          return await queryAction(connection);
        }
      }
      finally
      {
        AsyncDbLock.Release();
      }
    }

    /// <summary>
    /// Liefert den vollständigen SQL-String zur Erstellung aller Tabellen.
    /// </summary>
    private string GetCreationSQL()
    {
      return @"PRAGMA foreign_keys = ON;

-- I. Stammdaten-Tabellen (Lookup Tables)
CREATE TABLE IF NOT EXISTS Actor (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE,
    TMDbId INTEGER,
    Thumb BLOB
);
CREATE INDEX IF NOT EXISTS IX_Actor_TMDbId ON Actor(TMDbId);

CREATE TABLE IF NOT EXISTS Director (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS Studio (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS Genre (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS Country (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS Credit (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL UNIQUE
);

-- II. Haupttabellen (Inhaltstypen)
CREATE TABLE IF NOT EXISTS Movie (
    Id INTEGER PRIMARY KEY,
    ImdbId TEXT,
    TMDbId INTEGER,
    Title TEXT NOT NULL,
    OriginalTitle TEXT,
    CollectionId INTEGER,
    CollectionName TEXT,
    Year TEXT,
    ReleaseDate TEXT,
    Mpaa TEXT,
    Plot TEXT,
    Outline TEXT,
    Tagline TEXT,
    Runtime INTEGER,
    Rating REAL,
    Votes INTEGER,
    FolderPath TEXT NOT NULL UNIQUE,
    VideoFilePath TEXT,
    ScrapStatus INTEGER NOT NULL DEFAULT 1,
    NfoModified INTEGER,
    DateAdded TEXT NOT NULL,
    DateModified TEXT NOT NULL,
    JsonMetadata TEXT,
    NfoCreatedAtUtc TEXT
);

CREATE TABLE IF NOT EXISTS TvShow (
    Id INTEGER PRIMARY KEY,
    Title TEXT NOT NULL,
    Premiered TEXT,
    Status TEXT,
    Plot TEXT,
    FolderPath TEXT NOT NULL UNIQUE,
    NfoLastModified INTEGER,
    DateAdded TEXT NOT NULL,
    DateModified TEXT NOT NULL,
    TMDbId INTEGER,
    JsonMetadata TEXT
);

CREATE TABLE IF NOT EXISTS Episode (
    Id INTEGER PRIMARY KEY,
    TvShowId INTEGER NOT NULL,
    SeasonNumber INTEGER NOT NULL,
    EpisodeNumber INTEGER NOT NULL,
    Title TEXT NOT NULL,
    Aired TEXT,
    Plot TEXT,
    NfoPath TEXT NOT NULL UNIQUE,
    JsonMetadata TEXT,
    NfoLastModified INTEGER,
    DateAdded TEXT NOT NULL,
    DateModified TEXT NOT NULL,
    FOREIGN KEY (TvShowId) REFERENCES TvShow(Id) ON DELETE CASCADE
);

-- III. Verbindungstabellen (N:M Junction Tables)
CREATE TABLE IF NOT EXISTS MovieActor (
    MovieId INTEGER NOT NULL,
    ActorId INTEGER NOT NULL,
    Role TEXT,
    SortOrder INTEGER,
    PRIMARY KEY (MovieId, ActorId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (ActorId) REFERENCES Actor(Id)
);

CREATE TABLE IF NOT EXISTS MovieDirector (
    MovieId INTEGER NOT NULL,
    DirectorId INTEGER NOT NULL,
    PRIMARY KEY (MovieId, DirectorId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (DirectorId) REFERENCES Director(Id)
);

CREATE TABLE IF NOT EXISTS MovieStudio (
    MovieId INTEGER NOT NULL,
    StudioId INTEGER NOT NULL,
    PRIMARY KEY (MovieId, StudioId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (StudioId) REFERENCES Studio(Id)
);

CREATE TABLE IF NOT EXISTS MovieGenre (
    MovieId INTEGER NOT NULL,
    GenreId INTEGER NOT NULL,
    PRIMARY KEY (MovieId, GenreId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (GenreId) REFERENCES Genre(Id)
);

CREATE TABLE IF NOT EXISTS MovieCountry (
    MovieId INTEGER NOT NULL,
    CountryId INTEGER NOT NULL,
    PRIMARY KEY (MovieId, CountryId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (CountryId) REFERENCES Country(Id)
);

CREATE TABLE IF NOT EXISTS MovieCredit (
    MovieId INTEGER NOT NULL,
    CreditId INTEGER NOT NULL,
    PRIMARY KEY (MovieId, CreditId),
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (CreditId) REFERENCES Credit(Id)
);

-- V. Caching-Tabelle
CREATE TABLE IF NOT EXISTS ImageCache (
    Id INTEGER PRIMARY KEY,
    MovieId INTEGER,
    TvShowId INTEGER,
    EpisodeId INTEGER,
    Type TEXT NOT NULL,
    Data BLOB NOT NULL,
    FOREIGN KEY (MovieId) REFERENCES Movie(Id) ON DELETE CASCADE,
    FOREIGN KEY (TvShowId) REFERENCES TvShow(Id) ON DELETE CASCADE,
    FOREIGN KEY (EpisodeId) REFERENCES Episode(Id) ON DELETE CASCADE,
    CHECK (
        (MovieId IS NULL) +
        (TvShowId IS NULL) +
        (EpisodeId IS NULL) = 2
    )
);";
    }

  }
}
