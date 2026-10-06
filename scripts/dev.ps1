[CmdletBinding()]
param(
    [ValidateSet('Setup', 'Build', 'Test', 'Verify', 'Run')]
    [string]$Task = 'Verify',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$sdkVersion = (Get-Content (Join-Path $repoRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
$sdkDir = Join-Path $repoRoot '.dotnet'
$dotnetExe = Join-Path $sdkDir 'dotnet.exe'
$solution = Join-Path $repoRoot 'IPA-DN-FileCenter-VS2022.sln'
$testProject = Join-Path $repoRoot 'submodules/IPA-DN-Cores/Cores.NET/Dev.UnitTests/Dev.UnitTests.csproj'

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
        Invoke-Checked git @('submodule', 'sync', '--recursive')
        Invoke-Checked git @('submodule', 'update', '--init', '--recursive')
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
        throw 'Submodule is missing. Run .\scripts\dev.ps1 Setup first.'
    }

    switch ($Task) {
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
            Push-Location (Join-Path $repoRoot 'IPA-DN-FileCenter')
            try {
                Invoke-Checked $dotnetExe @('exec', (Join-Path $repoRoot "IPA-DN-FileCenter/bin/$Configuration/net6.0/IPA-DN-FileCenter.dll"), '/notelnet', 'Daemon', 'Test')
            }
            finally { Pop-Location }
        }
    }
}
finally { Pop-Location }
