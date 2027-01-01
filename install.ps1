# Installs Box for the current user from the latest release on GitHub. No administrator rights.
#   irm https://raw.githubusercontent.com/emrisca/Box/main/install.ps1 | iex
# Run it again to update. To remove Box: first use "Undo all setup" in Box, then run this file with -Uninstall.
param(
    [string]$Folder = "$env:LOCALAPPDATA\Programs\Box",
    [string]$From,              # a folder holding the release zip and its .sha256, instead of downloading
    [switch]$NoShortcut,
    [switch]$Uninstall
)
$ErrorActionPreference = "Stop"
$link = Join-Path ([Environment]::GetFolderPath("Programs")) "Box.lnk"

function InUse { Get-Process Box -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Folder, [StringComparison]::OrdinalIgnoreCase) } }

if ($Uninstall) {
    if (InUse) { throw "Box is running from $Folder. Close it, then run this again." }
    if (Test-Path "$Folder\Box.exe") { Remove-Item $Folder -Recurse -Force }
    if (-not $NoShortcut -and (Test-Path $link)) { Remove-Item $link }
    "Box was removed from $Folder."
    return
}

$work = Join-Path $env:TEMP ("box-install-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
try {
    if ($From) { Copy-Item "$From\Box-*.zip", "$From\Box-*.zip.sha256" $work }
    else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $release = Invoke-RestMethod "https://api.github.com/repos/emrisca/Box/releases/latest" -Headers @{ "User-Agent" = "Box-install" }
        foreach ($asset in $release.assets) { Invoke-WebRequest $asset.browser_download_url -OutFile (Join-Path $work $asset.name) -UseBasicParsing }
    }
    $zip = @(Get-ChildItem "$work\Box-*.zip")[0]
    if (-not $zip) { throw "The release has no Box zip." }
    $wanted = ((Get-Content "$($zip.FullName).sha256" -Raw) -split "\s+")[0]
    $got = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
    if ($got -ne $wanted) { throw "The download does not match its checksum, so nothing was installed." }

    if (InUse) { throw "Box is running from $Folder. Close it, then run this again to update." }
    Expand-Archive $zip.FullName "$work\files" -Force
    $exe = @(Get-ChildItem "$work\files" -Recurse -Filter Box.exe)[0]
    if (-not $exe) { throw "The zip holds no Box.exe." }
    New-Item -ItemType Directory $Folder -Force | Out-Null
    Copy-Item "$($exe.Directory.FullName)\*" $Folder -Recurse -Force

    if (-not $NoShortcut) {
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
        $shortcut.TargetPath = "$Folder\Box.exe"
        $shortcut.WorkingDirectory = $Folder
        $shortcut.Save()
    }
    "Box $((Get-Item "$Folder\Box.exe").VersionInfo.ProductVersion) is installed in $Folder" + $(if ($NoShortcut) { "." } else { " and in the Start menu." })
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
