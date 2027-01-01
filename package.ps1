# Makes dist\Box-v<version>.zip and its checksum from Box.exe. Used by release.py and by the GitHub build.
# The zip holds the program, the README and licences, and whatever those two pages link to. Nothing else.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = (Get-Item .\Box.exe).VersionInfo.ProductVersion
$files = @('Box.exe', 'README.md', 'LICENSE', 'THIRD-PARTY.md')
foreach ($page in 'README.md', 'THIRD-PARTY.md') {
    # ](link) in Markdown, src="link" and href="link" in HTML; web addresses and anchors are left alone
    foreach ($m in [regex]::Matches((Get-Content $page -Raw), '(?:\]\(|(?:src|href)=")([^)"#]+)')) {
        $link = $m.Groups[1].Value
        if ($link -match '^[a-z]+:') { continue }
        if (-not (Test-Path $link)) { throw "$page links to $link, which does not exist" }
        $files += $link
    }
}

Remove-Item dist -Recurse -Force -ErrorAction SilentlyContinue
foreach ($f in $files | Sort-Object -Unique) {
    $to = Join-Path 'dist\files' $f
    New-Item -ItemType Directory (Split-Path $to) -Force | Out-Null
    Copy-Item $f $to
}
$zip = "dist\Box-v$version.zip"
Compress-Archive -Path dist\files\* -DestinationPath $zip
Remove-Item dist\files -Recurse -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
"$hash  $(Split-Path $zip -Leaf)`n" | Set-Content "$zip.sha256" -NoNewline
Write-Host "$zip : $(($files | Sort-Object -Unique) -join ', ')"
