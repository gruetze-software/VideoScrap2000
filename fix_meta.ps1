$content = Get-Content 'c:\Users\c_sch\source\repos\MovieScrap2000\VideoScrap2000.Core\MetaDataService.cs' -Raw
$old = @"
string nfoFilePath = Path.Combine(folderPath, nfoFileName);
if (File.Exists(nfoFilePath))
		{
		try
		{
			nfoModifiedTimestamp = new FileInfo(nfoFilePath).LastWriteTimeUtc.Ticks;
		}
		catch
		{ /* Datei nicht gefunden / Fehler, setze auf 0 oder lade alten Wert.
             * Hier ignorieren wir den Fehler und verwenden den NFO-Wert aus der Transaktion. */ }

		// IDs
"@
$new = @"
string nfoFilePath = Path.Combine(folderPath, nfoFileName);
		if (File.Exists(nfoFilePath))
		{
			try
			{
				nfoModifiedTimestamp = new FileInfo(nfoFilePath).LastWriteTimeUtc.Ticks;
			}
			catch
			{ /* Datei nicht lesbar, Timestamp bleibt 0 */ }
		}

		// IDs
"@
if ($content.Contains($old)) {
    $content = $content.Replace($old, $new)
    Set-Content 'c:\Users\c_sch\source\repos\MovieScrap2000\VideoScrap2000.Core\MetaDataService.cs' -Value $content -Encoding UTF8
    Write-Host 'SUCCESS'
} else {
    Write-Host 'OLD NOT FOUND'
}