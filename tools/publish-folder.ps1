# What build.ps1 asks of the folder it publishes into: it refuses while the app runs from there, under
# its name now or the one it had, and with -Clear empties it of all but the app's data.
param([Parameter(Mandatory)][string]$Folder, [switch]$Clear)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$short = ([xml](Get-Content -Raw "$root\Directory.Build.props")).Project.PropertyGroup[0].AppShortName
$folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder).TrimEnd('\')

# a running copy holds its files open
$running = @(Get-Process $short, TarkovCompanion -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith("$folder\", [StringComparison]::OrdinalIgnoreCase) })
if ($running) { throw "Close the app that runs from $folder first." }

# the program is replaced, the old name's too; what the app wrote there stays
if ($Clear -and (Test-Path $folder)) {
    Get-ChildItem $folder -Force | Where-Object Name -ne 'data' | Remove-Item -Recurse -Force
}
