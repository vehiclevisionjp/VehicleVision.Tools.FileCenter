[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [int]$Port = 0,
    [switch]$Serve
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/VehicleVision.Internal.FileCenter'
$testRoot = Join-Path $repoRoot ('TestResults/smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
if (-not (Test-Path (Join-Path $project "bin/$Configuration/net10.0/VehicleVision.Internal.FileCenter.dll"))) { throw 'Build the application before running smoke.ps1.' }
Copy-Item -Path (Join-Path $project "bin/$Configuration/net10.0/*") -Destination $testRoot -Recurse -Force
Copy-Item -LiteralPath (Join-Path $project 'wwwroot') -Destination (Join-Path $testRoot 'wwwroot') -Recurse -Force
[IO.File]::WriteAllText((Join-Path $testRoot 'approot'), '')
if ($Port -eq 0) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $Port = $listener.LocalEndpoint.Port
    $listener.Stop()
}
$baseUrl = "http://localhost:$Port"
$configRoot = Join-Path $testRoot 'Local/App_VehicleVision.Internal.FileCenter/Config'
New-Item -ItemType Directory -Path (Join-Path $configRoot 'AppSettings'), (Join-Path $configRoot 'FileCenter') -Force | Out-Null
@{ Root = @{ HttpPorts = "$Port"; HttpsPorts = ''; LocalHostOnly = $true; IsDevelopmentMode = $true } } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $configRoot 'AppSettings/WebServer.json') -Encoding UTF8
@{ PIN = ''; WebSiteTitle = 'VehicleVision FileCenter'; SmtpHostname = ''; ShowRecipientNameTextBox = $true } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $configRoot 'FileCenter/Settings.json') -Encoding UTF8

$start = [Diagnostics.ProcessStartInfo]::new()
$localDotnet = Join-Path $repoRoot '.dotnet/dotnet.exe'
$start.FileName = if (Test-Path $localDotnet) { $localDotnet } else { (Get-Command dotnet).Source }
$start.Arguments = 'exec "' + (Join-Path $testRoot 'VehicleVision.Internal.FileCenter.dll') + '" /notelnet Daemon Test'
$start.WorkingDirectory = $testRoot
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$process = [Diagnostics.Process]::new()
$process.StartInfo = $start
Add-Type -AssemblyName System.Net.Http
$http = [Net.Http.HttpClient]::new()
$http.Timeout = [TimeSpan]::FromSeconds(30)
function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    Write-Output "PASS $Message"
}
function Get-Html([string]$Route) {
    return $http.GetStringAsync($baseUrl + $Route).GetAwaiter().GetResult()
}
function Post-Form([string]$Url, [hashtable]$Fields, [bool]$WithFile = $false, [int]$ExpectedStatus = 200) {
    $form = [Net.Http.MultipartFormDataContent]::new()
    try {
        foreach ($key in $Fields.Keys) { $form.Add([Net.Http.StringContent]::new([string]$Fields[$key]), $key) }
        if ($WithFile) {
            $bytes = [Text.Encoding]::UTF8.GetBytes('FileCenter frontend integration sample.')
            $form.Add([Net.Http.ByteArrayContent]::new($bytes), 'file_1', 'sample.txt')
        }
        $response = $http.PostAsync($Url, $form).GetAwaiter().GetResult()
        try {
            if ([int]$response.StatusCode -ne $ExpectedStatus) { throw "Unexpected HTTP status: $([int]$response.StatusCode), expected $ExpectedStatus" }
            return $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
        finally { $response.Dispose() }
    }
    finally { $form.Dispose() }
}
try {
    [void]$process.Start()
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline -and -not $process.HasExited) {
        try { $homeHtml = Get-Html '/'; $ready = $true; break }
        catch { Start-Sleep -Milliseconds 300 }
    }
    Assert-True $ready 'Isolated server started'
    Assert-True (Test-Path (Join-Path $testRoot 'Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json')) 'New application identity is used'
    Assert-True (-not (Test-Path (Join-Path $testRoot 'Local/App_IPA.DN.FileCenter'))) 'Legacy identity is not created'
    Assert-True ($homeHtml.Contains('data-upload-input') -and $homeHtml.Contains('data-upload-row hidden="hidden"')) 'Razor upload rows and hidden state rendered'
    Assert-True ($homeHtml.Contains('/dist/css/site.css?v=') -and $homeHtml.Contains('/dist/js/site.js?v=')) 'Versioned local assets referenced'
    Assert-True ($homeHtml -notmatch '<script[^>]+src="https?://|jquery|onchange=|onclick=') 'No CDN scripts, jQuery or inline handlers'
    foreach ($route in @('/u/', '/delete/', '/AppSettings/')) {
        $html = Get-Html $route
        Assert-True ($html.Contains('app-main')) "Route $route rendered with shared layout"
    }
    $css = Get-Html '/dist/css/site.css'
    $js = Get-Html '/dist/js/site.js'
    Assert-True ($css.Contains('.uk-button') -and $css -notmatch 'url\([^)]*webfonts') 'UIkit CSS served without missing icon fonts'
    Assert-True ($js.Contains('data-copy-target')) 'JavaScript bundle served'

    $fields = @{ json = 'true'; getfile = 'false'; getdir = 'false'; auth = 'false'; zip = 'false'; days = '1'; log = 'true'; dirname_1 = 'sample-dir' }
    $result = Post-Form ($baseUrl + '/Uploader/Upload') $fields $true | ConvertFrom-Json
    Assert-True ($result.NumFiles -eq 1) 'Named file_1 upload accepted'
    $bytes = $http.GetByteArrayAsync($result.GeneratedUrlFirstFileAuthCredentialDirect).GetAwaiter().GetResult()
    Assert-True ([Text.Encoding]::UTF8.GetString($bytes) -eq 'FileCenter frontend integration sample.') 'Uploaded file downloads unchanged'

    $fields.json = 'false'
    $resultHtml = Post-Form ($baseUrl + '/Uploader/Upload') $fields $true
    Assert-True ($resultHtml.Contains('data-copy-target="textbody"') -and $resultHtml.Contains('language-json')) 'Upload result renders copy action and JSON'
    $createForm = Get-Html '/u/'
    $createToken = [Net.WebUtility]::HtmlDecode([regex]::Match($createForm, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    $guestHtml = Post-Form ($baseUrl + '/u/Create') @{ auth = 'false'; days = '1'; log = 'true'; urlhint = 'manual-demo'; __RequestVerificationToken = $createToken }
    $json = [regex]::Match($guestHtml, '<code class="language-json">([\s\S]*?)</code>').Groups[1].Value
    $guest = [Net.WebUtility]::HtmlDecode($json) | ConvertFrom-Json
    Assert-True ($guest.GeneratedUrlUploadDir -like "$baseUrl/u/*") 'Guest area created with a local upload URL'
    $guestForm = $http.GetStringAsync($guest.GeneratedUrlUploadDir).GetAwaiter().GetResult()
    Assert-True ($guestForm.Contains('data-upload-input')) 'Guest upload form renders shared file selector'
    $guestResult = Post-Form $guest.GeneratedUrlUploadDir @{ json = 'false'; getfile = 'false'; getdir = 'false' } $true
    Assert-True ($guestResult.Contains('data-copy-target="textbody"')) 'Guest upload result renders'

    [void](Post-Form ($baseUrl + '/delete/') @{ url = $result.GeneratedUrlDirAuthCredentialDirect; code = $result.DeleteCode } $false 400)
    Write-Output 'PASS Emergency deletion rejects requests without antiforgery token'
    $deleteForm = Get-Html '/delete/'
    $token = [Net.WebUtility]::HtmlDecode([regex]::Match($deleteForm, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    Assert-True (-not [string]::IsNullOrEmpty($token)) 'Delete form includes antiforgery token'
    $deleted = Post-Form ($baseUrl + '/delete/') @{ url = $result.GeneratedUrlDirAuthCredentialDirect; code = $result.DeleteCode; __RequestVerificationToken = $token }
    Assert-True ($deleted.Contains('指定された URL は緊急削除されました')) 'Emergency deletion accepts generated code'
    $download = $http.GetAsync($result.GeneratedUrlFirstFileAuthCredentialDirect).GetAwaiter().GetResult()
    try { Assert-True (-not $download.IsSuccessStatusCode) 'Deleted URL rejects downloads' }
    finally { $download.Dispose() }
    & (Join-Path $PSScriptRoot 'drive-smoke.ps1') -BaseUrl $baseUrl -RuntimeRoot $testRoot
    if ($Serve) {
        @{ BaseUrl = $baseUrl; RuntimeRoot = $testRoot; GuestUrl = $guest.GeneratedUrlUploadDir } | ConvertTo-Json | Set-Content (Join-Path $repoRoot 'TestResults/manual-session.json') -Encoding UTF8
        Write-Output "Demo server ready: $baseUrl (stop by creating TestResults/stop-manual)"
        while (-not (Test-Path (Join-Path $repoRoot 'TestResults/stop-manual')) -and -not $process.HasExited) { Start-Sleep -Milliseconds 500 }
    }
    $process.StandardInput.WriteLine('')
    Assert-True ($process.WaitForExit(10000)) 'Server stops on Enter'
    Assert-True ($process.ExitCode -eq 0) 'Server exits successfully'
    Assert-True (-not $stdout.Result.Contains('Task exception:')) 'No background task exceptions during startup or workflows'
}
finally {
    if ($process.Id -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    if ($stdout) { [IO.File]::WriteAllText((Join-Path $testRoot 'stdout.log'), $stdout.Result) }
    if ($stderr) { [IO.File]::WriteAllText((Join-Path $testRoot 'stderr.log'), $stderr.Result) }
    $http.Dispose()
    $process.Dispose()
}
