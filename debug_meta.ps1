$content = Get-Content 'c:\Users\c_sch\source\repos\MovieScrap2000\VideoScrap2000.Core\MetaDataService.cs' -Raw
$idx = $content.IndexOf('nfoFilePath = Path.Combine(folderPath, nfoFileName)')
if ($idx -ge 0) {
    $snippet = $content.Substring($idx, 300)
    $snippet = $snippet.Replace("`r`n", '|NL|').Replace("`t", '|TAB|')
    Write-Host $snippet
} else {
    Write-Host 'NOT FOUND'
}