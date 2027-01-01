# Dot-source this before any dotnet or npm command:  . .\env.ps1
# Settings for one PC (where the SDK, caches and temporary files are, test folders) go into
# local\env.ps1, which is not in git. Another worktree uses the one of the main checkout.
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
# first-run steps of the SDK that change the user's certificates and PATH
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$own = Join-Path $PSScriptRoot 'local\env.ps1'
$pointer = Join-Path $PSScriptRoot '.git'
if (-not (Test-Path $own) -and (Test-Path $pointer -PathType Leaf) -and (Get-Content -Raw $pointer) -match 'gitdir:\s*(.+?)[\\/]\.git[\\/]worktrees[\\/]') {
    $own = Join-Path $Matches[1] 'local\env.ps1'
}
if (Test-Path $own) { . $own }
