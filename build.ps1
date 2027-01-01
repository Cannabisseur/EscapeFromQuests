# Builds everything, runs the tests and publishes the app into local\publish.
#   .\build.ps1              build, test, publish
#   .\build.ps1 -NoPublish   build and test only
# The published app needs the .NET 10 Desktop Runtime and the WebView2 runtime. Its data folder
# (local\publish\data, made when it first runs) is kept across builds. release.ps1 makes what
# players download.
param([switch]$NoPublish)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\env.ps1"
$publish = Join-Path $PSScriptRoot 'local\publish'
$node = (Get-Command node -CommandType Application | Select-Object -First 1).Source

# says so before the long build when the app runs from there
if (-not $NoPublish) { & "$PSScriptRoot\tools\publish-folder.ps1" -Folder $publish }

function Invoke-Dotnet {
    dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE." }
}

# Runs every test project and interface check side by side; they share nothing but the built files.
function Invoke-Checks {
    $logs = Join-Path $PSScriptRoot 'local\review\checks'
    New-Item -ItemType Directory -Force $logs | Out-Null
    $checks = @()
    foreach ($project in Get-ChildItem tests -Recurse -Filter *.csproj) {
        $checks += @{ Name = $project.BaseName; File = 'dotnet'; Args = "test `"$($project.FullName)`" -c Release --no-build --nologo" }
    }
    foreach ($script in Get-ChildItem src\TarkovApp.Ui\tools -Filter test-*.mjs) {
        $checks += @{ Name = $script.BaseName; File = $node; Args = "`"$($script.FullName)`"" }
    }
    foreach ($check in $checks) {
        $check.Log = Join-Path $logs "$($check.Name).log"
        $check.Process = Start-Process $check.File $check.Args -NoNewWindow -PassThru `
            -RedirectStandardOutput $check.Log -RedirectStandardError "$($check.Log).err"
        # without reading Handle here, ExitCode stays empty in Windows PowerShell
        $null = $check.Process.Handle
    }
    $failed = @()
    foreach ($check in $checks) {
        $check.Process.WaitForExit()
        if ($check.Process.ExitCode -eq 0) {
            $summary = Get-Content $check.Log | Where-Object { $_ -match 'Passed!' } | Select-Object -Last 1
            if (-not $summary) { $summary = 'ok' }
            Write-Host "$($check.Name): $summary"
        }
        else {
            $failed += $check.Name
            Get-Content $check.Log, "$($check.Log).err" | Write-Host
            Write-Host "$($check.Name): FAILED with exit code $($check.Process.ExitCode)"
        }
    }
    if ($failed) { throw "Failed: $($failed -join ', ')" }
}

Push-Location $PSScriptRoot
try {
    Invoke-Dotnet build EscapeFromQuests.slnx -c Release --nologo

    # the interface checks read the mock data, which is made from downloaded data and not in git
    if (-not $env:TARKOV_FULL_DATA) {
        & $node tools\get-data.mjs
        if ($LASTEXITCODE -ne 0) { throw "get-data.mjs failed with exit code $LASTEXITCODE." }
    }
    & $node src\TarkovApp.Ui\tools\make-mock.mjs
    if ($LASTEXITCODE -ne 0) { throw "make-mock.mjs failed with exit code $LASTEXITCODE." }
    Invoke-Checks
    if ($NoPublish) { return }

    & "$PSScriptRoot\tools\publish-folder.ps1" -Folder $publish -Clear
    Invoke-Dotnet publish src\TarkovApp.Shell\TarkovApp.Shell.csproj -c Release -o $publish --nologo
}
finally {
    Pop-Location
}

if (-not (Test-Path (Join-Path $publish 'wwwroot\index.html'))) {
    Write-Warning 'No interface in src\TarkovApp.Ui\wwwroot yet: run the app with --ui <folder>.'
}
$short = ([xml](Get-Content -Raw "$PSScriptRoot\Directory.Build.props")).Project.PropertyGroup[0].AppShortName
Write-Host "Published: $publish\$short.exe"
