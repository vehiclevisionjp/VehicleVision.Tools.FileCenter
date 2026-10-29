[CmdletBinding()]
param(
    [ValidateSet('Setup', 'Build', 'Test', 'Verify', 'Run', 'Debug')]
    [string]$Task = 'Verify',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$sdkVersion = (Get-Content (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
$sdkDir = Join-Path $repoRoot '.dotnet'
$dotnetExe = Join-Path $sdkDir 'dotnet.exe'
if (-not (Test-Path (Join-Path $sdkDir "sdk/$sdkVersion"))) {
    $systemDotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($systemDotnet) {
        $systemSdkDir = Split-Path -Parent $systemDotnet.Source
        if (Test-Path (Join-Path $systemSdkDir "sdk/$sdkVersion")) {
            $sdkDir = $systemSdkDir
            $dotnetExe = $systemDotnet.Source
        }
    }
}
$solution = Join-Path $repoRoot 'VehicleVision.Internal.FileCenter.sln'
$testProject = Join-Path $repoRoot 'tests/VehicleVision.Internal.Cores.Tests/VehicleVision.Internal.Cores.Tests.csproj'

function Invoke-Checked {
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Executable failed with exit code $LASTEXITCODE."
    }
}

Push-Location $repoRoot
try {
    $env:DOTNET_ROOT = $sdkDir
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:DOTNET_CLI_HOME = Join-Path $repoRoot '.cli'
    $env:NUGET_PACKAGES = Join-Path $repoRoot '.packages'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

    if ($Task -eq 'Setup') {
        if (-not (Test-Path (Join-Path $sdkDir "sdk/$sdkVersion"))) {
            $toolsDir = Join-Path $repoRoot '.tools'
            New-Item -ItemType Directory -Force $toolsDir | Out-Null
            $installer = Join-Path $toolsDir 'dotnet-install.ps1'
            Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
            & $installer -Version $sdkVersion -InstallDir $sdkDir -NoPath
            if (-not (Test-Path (Join-Path $sdkDir "sdk/$sdkVersion"))) {
                throw "SDK $sdkVersion installation failed."
            }
        }
    }

    if (-not (Test-Path $dotnetExe)) {
        throw 'Run .\scripts\dev.ps1 Setup first to install the repository-local SDK.'
    }
    if (-not (Test-Path $testProject)) {
        throw 'VehicleVision.Internal.Cores sources are missing. Restore src/VehicleVision.Internal.Cores and tests from this repository.'
    }

    $frontendDir = Join-Path $repoRoot 'src/VehicleVision.Internal.FileCenter/Frontend'
    Push-Location $frontendDir
    try {
        if ($Task -eq 'Setup') {
            Invoke-Checked 'npm.cmd' @('ci', '--no-fund', '--no-audit')
        }
        if ($Task -in @('Verify', 'Test')) {
            Invoke-Checked 'npm.cmd' @('run', 'verify')
        }
        else {
            Invoke-Checked 'npm.cmd' @('run', 'build')
        }
    }
    finally { Pop-Location }

    switch ($Task) {
        'Debug' {
            $debugConfig = Join-Path $repoRoot 'src/VehicleVision.Internal.FileCenter/Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json'
            if (-not (Test-Path -LiteralPath $debugConfig)) {
                New-Item -ItemType Directory -Force (Split-Path -Parent $debugConfig) | Out-Null
                $json = @{ Root = @{ HttpPorts = '18081'; HttpsPorts = ''; LocalHostOnly = $true; IsDevelopmentMode = $true } } | ConvertTo-Json -Depth 5
                [IO.File]::WriteAllText($debugConfig, $json, (New-Object System.Text.UTF8Encoding($false)))
            }
            Invoke-Checked $dotnetExe @('build', $solution, '-c', 'Debug', '--nologo')
        }
        'Setup' {
            Invoke-Checked $dotnetExe @('restore', $solution, '--nologo')
        }
        'Build' {
            Invoke-Checked $dotnetExe @('build', $solution, '-c', $Configuration, '--nologo')
        }
        'Test' {
            Invoke-Checked $dotnetExe @('test', $testProject, '-c', $Configuration, '--nologo',
                '--logger', "trx;LogFileName=cores-$Configuration.trx", '--results-directory', (Join-Path $repoRoot 'TestResults'))
        }
        'Verify' {
            Invoke-Checked $dotnetExe @('build', $solution, '-c', $Configuration, '--no-incremental', '--nologo')
            Invoke-Checked $dotnetExe @('test', $testProject, '-c', $Configuration, '--no-build', '--no-restore', '--nologo',
                '--logger', "trx;LogFileName=cores-$Configuration.trx", '--results-directory', (Join-Path $repoRoot 'TestResults'))
        }
        'Run' {
            Invoke-Checked $dotnetExe @('build', $solution, '-c', $Configuration, '--nologo')
            Push-Location (Join-Path $repoRoot 'src/VehicleVision.Internal.FileCenter')
            try {
                Invoke-Checked $dotnetExe @('exec', (Join-Path $repoRoot "src/VehicleVision.Internal.FileCenter/bin/$Configuration/net10.0/VehicleVision.Internal.FileCenter.dll"), '/notelnet', 'Daemon', 'Test')
            }
            finally { Pop-Location }
        }
    }
}
finally { Pop-Location }
