# Makes a release's downloads: builds, runs every check, publishes and packs with Velopack into
# local\release: installer, portable zip, update package and, when an earlier version is there, a
# delta. It never uploads anything and never contacts GitHub.
#   .\release.ps1 -Version 1.2.0
#   .\release.ps1 -Version 1.2.0 -Notes notes.md      with release notes (Markdown)
# For the update test: a package under a test id and title, with no shortcuts, into
# local\release-test, that can be driven through the web view.
#   .\release.ps1 -Version 0.1.0 -Test [-SkipChecks]
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Notes,
    [switch]$Test,
    [switch]$SkipChecks
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
. "$root\env.ps1"

if ($Version -notmatch '^(0|[1-9]\d*)(\.(0|[1-9]\d*)){2}$') { throw 'The version is three numbers, such as 1.2.0.' }
if ($SkipChecks -and -not $Test) { throw '-SkipChecks is for -Test packages only.' }
if ($Notes) { $Notes = (Resolve-Path $Notes).Path }

$props = ([xml](Get-Content -Raw "$root\Directory.Build.props")).Project.PropertyGroup[0]
$name = $props.AppName
$short = $props.AppShortName
$id = $props.AppPackId
$title = $name
$shortcuts = 'Desktop,StartMenuRoot'
$out = Join-Path $root 'local\release'
if ($Test) {
    $id += 'Test'
    $title += ' (test)'
    $shortcuts = 'None'
    $out = Join-Path $root 'local\release-test'
}
$work = Join-Path $root 'local\release-work'

$feed = Join-Path $out 'releases.win.json'
if (Test-Path $feed) {
    $newer = @((Get-Content -Raw $feed | ConvertFrom-Json).Assets | Where-Object { [version]$_.Version -ge [version]$Version })
    if ($newer) { throw "$out already has version $($newer[0].Version); a release has to be newer." }
}

function Invoke-Dotnet {
    dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE." }
}

Push-Location $root
try {
    Invoke-Dotnet tool restore
    if (-not $SkipChecks) { & "$root\build.ps1" -NoPublish }

    # nothing built for development may slip in: an up to date build would keep this PC's paths
    foreach ($project in Get-ChildItem src -Directory) {
        foreach ($build in 'bin\Release', 'obj\Release') {
            $path = Join-Path $project.FullName $build
            if (Test-Path $path) { Remove-Item $path -Recurse -Force }
        }
    }
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    $app = Join-Path $work 'app'
    New-Item -ItemType Directory -Force $app, $out | Out-Null

    $shell = 'src\TarkovApp.Shell\TarkovApp.Shell.csproj'
    $properties = @('-p:ReleasePackage=true', "-p:Version=$Version")
    if ($Test) { $properties += '-p:TestBuild=true' }
    Invoke-Dotnet restore $shell @properties
    $licences = Join-Path $work 'Licences.txt'
    & "$root\tools\release\licences.ps1" -Assets "$root\src\TarkovApp.Shell\obj\project.assets.json" -AppName $name -Out $licences
    Invoke-Dotnet publish $shell -c Release --no-restore -o $app @properties "-p:LicencesFile=$licences" --nologo

    Copy-Item $licences (Join-Path $app 'Licences.txt')
    $readme = @"
$title $Version

$($props.AppDescription)

$($props.AppDisclaimer)

Needs Windows 10 or 11 (64-bit) and Microsoft's WebView2 runtime, which Windows usually has already;
the app says so when it is missing.

Your progress and settings are in the "data" folder one level above this one. Updates and running
a newer installer keep it; uninstalling the app, or deleting its folder, removes it.

Licences: Licences.txt beside this file, and in the app under Settings, About.
"@
    [IO.File]::WriteAllText((Join-Path $app 'Readme.txt'), ($readme -replace "`r?`n", "`r`n") + "`r`n")

    $splash = Join-Path $work 'splash.png'
    & "$root\tools\icon\make-icon.ps1" -Splash $splash -Name $title -Lines $props.AppDescription, $props.AppDisclaimer

    $pack = @('vpk', 'pack', '--packId', $id, '--packVersion', $Version, '--packDir', $app, '--mainExe', "$short.exe",
        '--packTitle', $title, '--packAuthors', $name, '--icon', "$root\src\TarkovApp.Shell\app.ico", '--runtime', 'win-x64',
        '--shortcuts', $shortcuts, '--splashImage', $splash, '--splashProgressColor', '#e78d19', '--outputDir', $out,
        '--yes', '--skip-updates')
    if ($Notes) { $pack += '--releaseNotes', $Notes }
    Invoke-Dotnet @pack

    # names that say what a download is
    $renames = @{ "$id-win-Setup.exe" = "$short-$Version-setup.exe"; "$id-win-Portable.zip" = "$short-$Version-portable.zip" }
    foreach ($made in @($renames.Keys)) { Move-Item -Force (Join-Path $out $made) (Join-Path $out $renames[$made]) }
    $assets = Get-Content -Raw "$out\assets.win.json" | ConvertFrom-Json
    foreach ($asset in $assets) {
        if ($renames.ContainsKey($asset.RelativeFileName)) { $asset.RelativeFileName = $renames[$asset.RelativeFileName] }
    }
    [IO.File]::WriteAllText("$out\assets.win.json", (ConvertTo-Json -InputObject @($assets) -Compress))

    # nothing shipped may name this PC or its user, and what a player unpacks has no development files
    $email = if (Get-Command git -ErrorAction SilentlyContinue) { git config user.email }
    # Documents may sit in another account's folder than the one that runs this
    $documents = [Environment]::GetFolderPath('MyDocuments')
    $users = @($env:USERNAME) + @($env:USERPROFILE, $documents | ForEach-Object { if ($_ -match '\\Users\\([^\\]+)') { $Matches[1] } })
    $paths = $root, (Split-Path $root), $env:USERPROFILE, $documents, $env:NUGET_PACKAGES, $env:DOTNET_ROOT, $env:DOTNET_CLI_HOME, $env:TEMP
    $secrets = @($users + @($env:COMPUTERNAME, $email) + $paths + ($paths -replace '\\', '/') + ($paths -replace '\\', '\\') |
            Where-Object { $_ -and $_.Length -ge 4 } | Select-Object -Unique)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $check = Join-Path $work 'check'
    [IO.Compression.ZipFile]::ExtractToDirectory("$out\$short-$Version-portable.zip", "$check\portable")
    [IO.Compression.ZipFile]::ExtractToDirectory("$out\$id-$Version-full.nupkg", "$check\full")
    & "$root\tools\release\check-files.ps1" -Folder "$check\portable" -Secrets $secrets -Tidy
    & "$root\tools\release\check-files.ps1" -Folder "$check\full" -Secrets $secrets
    & "$root\tools\release\check-files.ps1" -Folder $out -Secrets $secrets
}
finally {
    Pop-Location
}

Write-Host "`n$title $Version, in $out"
Get-ChildItem $out -File | Sort-Object Name | ForEach-Object { Write-Host ('{0,13:N0}  {1}' -f $_.Length, $_.Name) }
