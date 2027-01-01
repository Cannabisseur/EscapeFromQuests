# Puts every licence text of what a release ships into one file: the app's own MIT licence first, then
# the third parties'. Fails when the release has a package this script does not know, so that a new one
# cannot ship without its licence. release.ps1 runs it after the publish it describes.
param(
    # the publish's project.assets.json: which packages and runtime versions went in
    [Parameter(Mandatory)][string]$Assets,
    [Parameter(Mandatory)][string]$AppName,
    [Parameter(Mandatory)][string]$Out
)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$packages = $env:NUGET_PACKAGES

$assetsData = Get-Content -Raw $Assets | ConvertFrom-Json
$target = $assetsData.targets.PSObject.Properties | Where-Object Name -like '*/win-x64' | Select-Object -First 1
$shipped = @{}
foreach ($library in $target.Value.PSObject.Properties) {
    if ($library.Value.type -ne 'package') { continue }
    $id, $version = $library.Name -split '/'
    $shipped[$id] = $version
}
foreach ($framework in $assetsData.project.frameworks.PSObject.Properties) {
    foreach ($download in $framework.Value.downloadDependencies) {
        $shipped[$download.name] = ($download.version -replace '[\[\]]', '' -split ',')[0]
    }
}

function Read-Text([string]$Path) { ([IO.File]::ReadAllText($Path) -replace "`r`n", "`n").Trim("`n") }

function Get-PackageFile([string]$Id, [string]$File) {
    Join-Path $packages "$($Id.ToLowerInvariant())\$($shipped[$Id])\$File"
}

$mit = @'
MIT License

{0}

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the
following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO
EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR
THE USE OR OTHER DEALINGS IN THE SOFTWARE.
'@ -replace "`r`n", "`n"

$leaflet = Read-Text (Join-Path $root 'src\TarkovApp.Ui\wwwroot\lib\leaflet\LICENSE')
$oxanium = Read-Text (Join-Path $root 'src\TarkovApp.Ui\wwwroot\fonts\Oxanium-OFL.txt')
$mapCode = (Read-Text (Join-Path $root 'src\TarkovApp.Ui\wwwroot\THIRD-PARTY.txt')) -split '(?m)^-{20,}$' | Select-Object -Last 1

# Each part: its name and licence, the packages it covers, and its text.
$parts = @(
    @{ Name = '.NET runtime (Microsoft), MIT, with its own third-party notices'
        Packages = 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.AspNetCore.App.Runtime.win-x64', 'Microsoft.NET.ILLink.Tasks'
        Text = { (Read-Text (Get-PackageFile 'Microsoft.NETCore.App.Runtime.win-x64' 'LICENSE.TXT')) + "`n`n" +
                 (Read-Text (Get-PackageFile 'Microsoft.NETCore.App.Runtime.win-x64' 'THIRD-PARTY-NOTICES.TXT')) } }
    @{ Name = '.NET desktop runtime with WPF (Microsoft), MIT'
        Packages = 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
        Text = { Read-Text (Get-PackageFile 'Microsoft.WindowsDesktop.App.Runtime.win-x64' 'LICENSE') } }
    @{ Name = 'Windows SDK .NET projection and C#/WinRT runtime (Microsoft)'
        Packages = 'Microsoft.Windows.SDK.NET.Ref'
        Text = { "Microsoft.Windows.SDK.NET.dll is redistributed under the Windows SDK licence terms:`n" +
                 "https://aka.ms/WinSDKLicenseURL`n`nWinRT.Runtime.dll (C#/WinRT):`n`n" +
                 ($mit -f 'Copyright (c) Microsoft Corporation.') } }
    @{ Name = 'Microsoft Edge WebView2 SDK'
        Packages = 'Microsoft.Web.WebView2'
        Text = { (Read-Text (Get-PackageFile 'Microsoft.Web.WebView2' 'LICENSE.txt')) + "`n`n" +
                 (Read-Text (Get-PackageFile 'Microsoft.Web.WebView2' 'NOTICE.txt')) } }
    @{ Name = 'Velopack (installer and updater), MIT'
        Packages = 'Velopack'
        Text = { $mit -f "Copyright (c) 2023 Caelan Sayler, (c) 2024 Velopack Ltd." } }
    @{ Name = 'Microsoft.Data.Sqlite (Microsoft), MIT'
        Packages = 'Microsoft.Data.Sqlite', 'Microsoft.Data.Sqlite.Core'
        Text = { $mit -f 'Copyright (c) Microsoft Corporation.' } }
    @{ Name = 'SQLitePCLRaw (SourceGear), Apache License 2.0'
        Packages = 'SQLitePCLRaw.bundle_e_sqlite3', 'SQLitePCLRaw.core', 'SQLitePCLRaw.lib.e_sqlite3', 'SQLitePCLRaw.provider.e_sqlite3'
        Text = { "Copyright 2014-2024 SourceGear, LLC`n`n" + (Read-Text (Join-Path $PSScriptRoot 'apache-2.0.txt')) } }
    @{ Name = 'SQLite, public domain'
        Packages = @()
        Text = { 'SQLite is in the public domain: https://sqlite.org/copyright.html' } }
    @{ Name = 'Leaflet (map display), BSD 2-Clause'
        Packages = @()
        Text = { $leaflet } }
    @{ Name = 'Oxanium (font), SIL Open Font License 1.1'
        Packages = @()
        Text = { $oxanium } }
    @{ Name = 'tarkov-dev (map projection and floor rules, ported), MIT'
        Packages = @()
        Text = { $mapCode.Trim("`n") } }
)

$known = $parts | ForEach-Object { $_.Packages }
$unknown = @($shipped.Keys | Where-Object { $known -notcontains $_ })
if ($unknown) { throw "No licence text for: $($unknown -join ', '). Add it to tools\release\licences.ps1." }

$appLicence = Read-Text (Join-Path $root 'LICENSE')
$text = [Text.StringBuilder]::new()
$null = $text.Append("$AppName`n`n" +
    "The code of this app is under the MIT licence below. It covers only the app's own code, not game`n" +
    "data, item pictures or map drawings: those belong to their owners and keep their own terms.`n`n" +
    "$appLicence`n`n`n" +
    "Third parties`n=============`n`n")
foreach ($part in $parts) { $null = $text.Append("  $($part.Name)`n") }
$null = $text.Append("`nNot part of the app, loaded from the internet when used and shown with their authors there:`n" +
    "  game data and item pictures from tarkov.dev`n" +
    "  map drawings by Shebuka and the tarkov-dev contributors, CC BY-NC-SA 4.0`n" +
    "  wiki pages from the Escape from Tarkov wiki on Fandom, under the wiki's own terms`n")
foreach ($part in $parts) {
    $line = '-' * 98
    $null = $text.Append("`n`n$line`n$($part.Name)`n$line`n`n$(& $part.Text)`n")
}
[IO.File]::WriteAllText($Out, ($text.ToString() -replace "`n", "`r`n"), [Text.UTF8Encoding]::new($false))
