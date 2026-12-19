[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [int]$Port = 0,
    [switch]$Serve,
    [switch]$ManagedHost,
    [string]$PublishPath,
    [switch]$BlobStorage,
    [switch]$ListenOnAllInterfaces,
    [string]$SyntheticSiteCidrs = '127.0.0.1/32,::1/128',
    [ValidateSet('', 'both', 'password', 'sso', 'none')][string]$LoginUiMode = ''
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/VehicleVision.Internal.vFileCenter'
$testRoot = Join-Path $repoRoot ('TestResults/smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
if ($PublishPath) {
    $resolvedPublish = (Resolve-Path -LiteralPath $PublishPath).Path
    if (-not (Test-Path (Join-Path $resolvedPublish 'VehicleVision.Internal.vFileCenter.dll'))) { throw 'Published application is missing.' }
    Copy-Item -Path (Join-Path $resolvedPublish '*') -Destination $testRoot -Recurse -Force
} else {
    if (-not (Test-Path (Join-Path $project "bin/$Configuration/net10.0/VehicleVision.Internal.vFileCenter.dll"))) { throw 'Build the application before running smoke.ps1.' }
    Copy-Item -Path (Join-Path $project "bin/$Configuration/net10.0/*") -Destination $testRoot -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $project 'wwwroot') -Destination (Join-Path $testRoot 'wwwroot') -Recurse -Force
}
$runtimeRoot = if ($ManagedHost) { Join-Path $testRoot 'runtime-data' } else { $testRoot }
[IO.File]::WriteAllText((Join-Path $testRoot 'approot'), '')
if ($Port -eq 0) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $Port = $listener.LocalEndpoint.Port
    $listener.Stop()
}
$baseUrl = "http://localhost:$Port"
if ($ListenOnAllInterfaces -and -not $ManagedHost) { throw 'The container listen option requires ManagedHost.' }
$configRoot = Join-Path $runtimeRoot 'Local/App_VehicleVision.Internal.FileCenter/Config'
New-Item -ItemType Directory -Path (Join-Path $configRoot 'AppSettings'), (Join-Path $configRoot 'FileCenter') -Force | Out-Null
@{ Root = @{ HttpPorts = "$Port"; HttpsPorts = ''; LocalHostOnly = $true; IsDevelopmentMode = $true } } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $configRoot 'AppSettings/WebServer.json') -Encoding UTF8
@{ PIN = ''; WebSiteTitle = 'VehicleVision vFileCenter'; SmtpHostname = ''; ShowRecipientNameTextBox = $true } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $configRoot 'FileCenter/Settings.json') -Encoding UTF8
if ($LoginUiMode) {
    if ($Serve) { throw 'Login UI fixtures cannot be used as a persistent demo.' }
    $SyntheticSiteCidrs = if ($LoginUiMode -in @('both', 'password')) { '127.0.0.1/32,::1/128' } else { '192.0.2.0/24' }
    if ($LoginUiMode -in @('both', 'sso')) {
        New-Item -ItemType Directory -Path (Join-Path $configRoot 'Identity') -Force | Out-Null
        $fixtureKey = [Security.Cryptography.RSA]::Create(2048)
        try {
            $fixtureRequest = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Synthetic FileCenter IdP', $fixtureKey, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
            $fixtureCertificate = $fixtureRequest.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(1))
            try {
                @{ SamlEnabled = $true; SamlEntityId = 'urn:example:vfilecenter:test'; SamlPublicBaseUrl = 'https://filecenter.example.invalid'; SamlIdpIssuer = 'https://idp.example.invalid'; SamlSsoUrl = 'https://idp.example.invalid/saml'; SamlCertificatePem = $fixtureCertificate.ExportCertificatePem() } | ConvertTo-Json | Set-Content (Join-Path $configRoot 'Identity/Authentication.json') -Encoding UTF8
            } finally { $fixtureCertificate.Dispose() }
        } finally { $fixtureKey.Dispose() }
    }
}

$start = [Diagnostics.ProcessStartInfo]::new()
$localDotnet = Join-Path $repoRoot '.dotnet/dotnet.exe'
$start.FileName = if (Test-Path $localDotnet) { $localDotnet } else { (Get-Command dotnet).Source }
$start.Arguments = 'exec "' + (Join-Path $testRoot 'VehicleVision.Internal.vFileCenter.dll') + '" /notelnet Daemon Test'
if ($ManagedHost) { $start.Arguments = 'exec "' + (Join-Path $testRoot 'VehicleVision.Internal.vFileCenter.dll') + '" --web --urls ' + $(if ($ListenOnAllInterfaces) { "http://0.0.0.0:$Port" } else { $baseUrl }) }
$start.EnvironmentVariables['FILECENTER_DATA_ROOT'] = $runtimeRoot
$start.EnvironmentVariables['FILECENTER_LOCAL_PASSWORD_ALLOWED_CIDRS'] = $SyntheticSiteCidrs
$start.EnvironmentVariables['FILECENTER_TRUSTED_PROXY_IPS'] = ''
$start.EnvironmentVariables['CORES_LOCAL_DIRECTORY'] = Join-Path $runtimeRoot 'Local'
$start.EnvironmentVariables['FILECENTER_DATABASE_PROVIDER'] = 'SQLite'
$start.EnvironmentVariables['FILECENTER_DATABASE_CONNECTION_STRING'] = 'Data Source=' + (Join-Path $runtimeRoot 'Local/App_VehicleVision.Internal.FileCenter/Drive.db') + ';Pooling=False'
$start.EnvironmentVariables['FILECENTER_SESSION_PROVIDER'] = 'Inproc'
$start.EnvironmentVariables['FILECENTER_FILE_STORAGE_PROVIDER'] = if ($BlobStorage) { 'AzureBlob' } else { 'Local' }
$start.EnvironmentVariables['FILECENTER_BLOB_PREFIX'] = ''
if ($BlobStorage) {
    if (-not $env:FILECENTER_TEST_BLOB_CONNECTION_STRING) { throw 'Set FILECENTER_TEST_BLOB_CONNECTION_STRING for isolated Blob smoke tests.' }
    $start.EnvironmentVariables['FILECENTER_BLOB_CONNECTION_STRING'] = $env:FILECENTER_TEST_BLOB_CONNECTION_STRING
    $start.EnvironmentVariables['FILECENTER_BLOB_CONTAINER_NAME'] = 'filecenter-test-' + [Guid]::NewGuid().ToString('N')
}
$start.EnvironmentVariables['FILECENTER_FILE_STORAGE_PATH'] = Join-Path $runtimeRoot 'Local/App_VehicleVision.Internal.FileCenter/PrivateFiles'
foreach ($setting in @('FILECENTER_DATA_PROTECTION_CERTIFICATE_PATH', 'FILECENTER_DATA_PROTECTION_CERTIFICATE_PASSWORD', 'FILECENTER_DATA_PROTECTION_CERTIFICATE_THUMBPRINT', 'FILECENTER_LEGACY_STORAGE_PATH', 'WEBSITE_SITE_NAME', 'WEBSITE_INSTANCE_ID')) { $start.EnvironmentVariables.Remove($setting) }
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
function Post-Form([string]$Url, [hashtable]$Fields, [bool]$WithFile = $false, [int]$ExpectedStatus = 200, [Net.Http.HttpClient]$Client = $http) {
    $form = [Net.Http.MultipartFormDataContent]::new()
    try {
        foreach ($key in $Fields.Keys) { $form.Add([Net.Http.StringContent]::new([string]$Fields[$key]), $key) }
        if ($WithFile) {
            $bytes = [Text.Encoding]::UTF8.GetBytes('FileCenter frontend integration sample.')
            $form.Add([Net.Http.ByteArrayContent]::new($bytes), 'file_1', 'sample.txt')
        }
        $response = $Client.PostAsync($Url, $form).GetAwaiter().GetResult()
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
    if ($ManagedHost) {
        $process.StandardInput.Close()
        Assert-True ((Get-Html '/healthz').Contains('"ready"')) 'Managed host exposes readiness without stdin control'
        Assert-True (-not (Test-Path (Join-Path $testRoot 'Local'))) 'Managed host writes outside the deployed application directory'
        Assert-True (-not (Test-Path (Join-Path $testRoot 'Log'))) 'No log writes under the read-only application root'
        Assert-True (Test-Path (Join-Path $runtimeRoot 'Log/Info/*.log')) 'Startup log is written under the runtime data root'
    }
    Assert-True (Test-Path (Join-Path $runtimeRoot 'Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json')) 'Existing runtime application identity is preserved'
    Assert-True (-not (Test-Path (Join-Path $testRoot 'Local/App_IPA.DN.FileCenter'))) 'Legacy identity is not created'
    Assert-True ($homeHtml.Contains('/dist/css/site.css?v=') -and $homeHtml.Contains('/dist/js/site.js?v=')) 'Versioned local assets referenced'
    Assert-True ($homeHtml.Contains('vv-header vv-app-header') -and $homeHtml.Contains('vv-brand-icon') -and $homeHtml.Contains('width="32"')) 'Published layout uses the common product header'
    $header = [regex]::Match($homeHtml, '<header[\s\S]*?</header>').Value
    Assert-True ($header.Contains('data-theme-set="light"') -and $header.Contains('data-theme-set="dark"') -and $header.Contains('data-theme-set="auto"')) 'Theme controls are available in the common header'
    foreach ($asset in @('/design-reference/css/colors-explicit.css', '/design-reference/css/app-base.css', '/design-reference/css/app-fonts.css', '/design-reference/css/app-icons.css', '/design-reference/tokens/export/uikit-theme-explicit.css', '/design-reference/components/app-ui.css', '/design-reference/components/app-layout.css', '/design-reference/components/app-theme-init.js', '/design-reference/components/app-login-tabs.css', '/design-reference/components/app-login-tabs.js', '/images/vfilecenter/favicon.svg')) {
        Assert-True ((Get-Html $asset).Length -gt 0) "Published shared asset $asset is available"
    }
    Assert-True ($homeHtml -notmatch '<script[^>]+src="https?://|jquery|onchange=|onclick=') 'No CDN scripts, jQuery or inline handlers'
    if ($LoginUiMode) {
        $loginHtml = Get-Html '/Account/Login?returnUrl=%2FExplorer%3Floginqa%3D1'
        [IO.File]::WriteAllText((Join-Path $testRoot "login-$LoginUiMode-get.html"), $loginHtml)
        $localAvailable = $LoginUiMode -in @('both', 'password')
        $ssoAvailable = $LoginUiMode -in @('both', 'sso')
        Assert-True ($loginHtml.Contains('data-vv-login-panel="local"') -eq $localAvailable) 'Login exposes the local panel only for approved office clients'
        Assert-True ($loginHtml.Contains('data-vv-login-panel="sso"') -eq $ssoAvailable) 'Login exposes SSO only when it is configured'
        Assert-True ($loginHtml -notmatch '<section[^>]*data-vv-login-panel[^>]*\shidden(?:\s|=|>)') 'Both available methods remain visible without JavaScript'
        Assert-True (-not $loginHtml.Contains('ゲスト・PINアクセスを利用する')) 'Login page does not offer a guest shortcut to transfer creation'
        if ($ssoAvailable) {
            Assert-True ($loginHtml.Contains('data-vv-login-selected="sso"')) 'Initial login prefers SSO'
            Assert-True ($loginHtml.Contains('Google Workspace でログイン')) 'SSO uses the shared action label'
            Assert-True ($loginHtml.Contains('/Saml/Login?returnUrl=')) 'SSO retains its server authentication route and return URL'
        }
        if ($localAvailable) {
            $loginToken = [Net.WebUtility]::HtmlDecode([regex]::Match($loginHtml, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
            Assert-True (-not [string]::IsNullOrEmpty($loginToken)) 'Local login retains an antiforgery token'
            [void](Post-Form ($baseUrl + '/Account/Login') @{ UserName = 'login-ui-missing'; Password = 'UI-only-password-123!' } $false 400)
            Assert-True $true 'Local login rejects a POST without antiforgery protection'
            $attemptedUser = 'login-ui-<missing>&"'
            $invalidLogin = Post-Form ($baseUrl + '/Account/Login') @{ UserName = $attemptedUser; Password = 'UI-only-password-123!'; ReturnUrl = '/Explorer?loginqa=1'; __RequestVerificationToken = $loginToken }
            [IO.File]::WriteAllText((Join-Path $testRoot "login-$LoginUiMode-error.html"), $invalidLogin)
            Assert-True ($invalidLogin.Contains('data-vv-login-selected="local"')) 'Failed local login reopens the local method'
            $userInput = [regex]::Match($invalidLogin, '<input[^>]*name="UserName"[^>]*>').Value
            $userValue = [Net.WebUtility]::HtmlDecode([regex]::Match($userInput, 'value="([^"]*)"').Groups[1].Value)
            Assert-True ($userValue -eq $attemptedUser) 'Failed login preserves and encodes the attempted user ID'
            Assert-True (-not $invalidLogin.Contains('UI-only-password-123!')) 'Failed login never redisplays the submitted password'
            Assert-True ($invalidLogin.Contains('value="/Explorer?loginqa=1"')) 'Failed login preserves its local return URL'
        } else {
            Assert-True (-not $loginHtml.Contains('name="Password"')) 'Disallowed ID and password inputs are not emitted'
            $deleteForm = Get-Html '/Invite/991231_000_login-check'
            $loginToken = [Net.WebUtility]::HtmlDecode([regex]::Match($deleteForm, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
            [void](Post-Form ($baseUrl + '/Account/Login') @{ UserName = 'login-ui-missing'; Password = 'UI-only-password-123!'; __RequestVerificationToken = $loginToken } $false 403)
            Assert-True $true 'Disallowed local login still fails on the server with valid CSRF protection'
        }
        return
    }

    $loginPage = Get-Html '/Account/Login'
    $loginToken = [Net.WebUtility]::HtmlDecode([regex]::Match($loginPage, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    $credentials = Get-Content -Raw (Join-Path $configRoot 'Identity/InitialAdministrator.json') | ConvertFrom-Json
    [void](Post-Form ($baseUrl + '/Account/Login') @{ UserName = $credentials.UserName; Password = $credentials.Password; ReturnUrl = '/'; __RequestVerificationToken = $loginToken })
    $uploadHtml = Get-Html '/Uploader'
    Assert-True ($uploadHtml.Contains('vv-standard-header') -and $uploadHtml.Contains('data-vv-app-launcher') -and $uploadHtml.Contains('app-launcher-standard.js')) 'Authenticated upload renders the standard header and launcher'
    Assert-True ($uploadHtml.Contains('data-upload-input') -and $uploadHtml.Contains('data-upload-row hidden="hidden"')) 'Razor upload rows and hidden state rendered after login'
    Assert-True ($uploadHtml -notmatch 'name="(urlhint|zip|veryshort|log)"' -and $uploadHtml.Contains('data-submit-progress=')) 'Send form hides retired controls and prepares visible submission progress'
    $uploadToken = [Net.WebUtility]::HtmlDecode([regex]::Match($uploadHtml, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    foreach ($route in @('/u/', '/urls', '/AppSettings/')) {
        $html = Get-Html $route
        Assert-True ($html.Contains('app-main')) "Route $route rendered with shared layout"
    }
    $css = Get-Html '/dist/css/site.css'
    $js = Get-Html '/dist/js/site.js'
    Assert-True ($css.Contains('.uk-button') -and $css -notmatch 'url\([^)]*webfonts') 'UIkit CSS served without missing icon fonts'
    Assert-True ($js.Contains('data-copy-target')) 'JavaScript bundle served'

    $fields = @{ json = 'true'; getfile = 'false'; getdir = 'false'; auth = 'false'; zip = 'true'; days = '1'; log = 'false'; veryshort = 'true'; urlhint = 'obsolete-sender'; dirname_1 = 'sample-dir'; __RequestVerificationToken = $uploadToken }
    $result = Post-Form ($baseUrl + '/Uploader/Upload') $fields $true | ConvertFrom-Json
    Assert-True ($result.NumFiles -eq 1) 'Named file_1 upload accepted'
    $external = [Net.Http.HttpClient]::new()
    try {
        $direct = $external.GetAsync($result.GeneratedUrlFirstFileDirect).GetAwaiter().GetResult()
        try { Assert-True ([int]$direct.StatusCode -eq 401) 'Direct download without an invitation is rejected even if auth=false was posted' }
        finally { $direct.Dispose() }
        $invitePage = $external.GetStringAsync($result.GeneratedUrlDownloadInviteWithCode).GetAwaiter().GetResult()
        Assert-True ($invitePage -notmatch 'data-vv-app-launcher|app-launcher-standard\.js') 'Guest invitation download does not render the app launcher'
        $bytes = $external.GetByteArrayAsync($result.GeneratedUrlFirstFileDirect).GetAwaiter().GetResult()
        Assert-True ($invitePage.Contains('sample-dir') -and [Text.Encoding]::UTF8.GetString($bytes) -eq 'FileCenter frontend integration sample.') 'Code-bearing link opens the directory and files for a guest'
        Assert-True (!$result.IsZipped -and $result.GeneratedUrlDir -match '_[a-z0-9]{16}/$' -and $invitePage.Contains('_accesslog')) 'Retired send flags cannot change the URL, enable ZIP, or disable access logs'
    } finally { $external.Dispose() }
    $manualExternal = [Net.Http.HttpClient]::new()
    try {
        $manualPage = $manualExternal.GetStringAsync($result.GeneratedUrlDownloadInvite).GetAwaiter().GetResult()
        Assert-True ($manualPage.Contains('id="invitation-code"') -and !$manualPage.Contains('sample-dir')) 'A download invite without a code prompts before granting access'
        $inviteToken = [Net.WebUtility]::HtmlDecode([regex]::Match($manualPage, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
        $denied = Post-Form $result.GeneratedUrlDownloadInvite @{code='wrong-invite';__RequestVerificationToken=$inviteToken} -Client $manualExternal
        Assert-True ($denied.Contains('id="invitation-code"') -and !$denied.Contains('sample-dir')) 'An incorrect download invitation cannot unlock the share'
        $opened = Post-Form $result.GeneratedUrlDownloadInvite @{code=$result.GeneratedPassword;__RequestVerificationToken=$inviteToken} -Client $manualExternal
        Assert-True ($opened.Contains('sample-dir')) 'Correct separately entered download invitation opens the share'
    } finally { $manualExternal.Dispose() }

    $encryptedFields = @{ json = 'true'; getfile = 'false'; getdir = 'false'; auth = 'true'; zip = 'false'; days = '1'; log = 'true'; __RequestVerificationToken = $uploadToken }
    $encrypted = Post-Form ($baseUrl + '/Uploader/Upload') $encryptedFields $true | ConvertFrom-Json
    $encryptedRequest = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get, $encrypted.GeneratedUrlFirstFileDirect)
    $encodedCredentials = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($encrypted.GeneratedUserName + ':' + $encrypted.GeneratedPassword))
    $encryptedRequest.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Basic', $encodedCredentials)
    $encryptedResponse = $http.SendAsync($encryptedRequest).GetAwaiter().GetResult()
    try { [void]$encryptedResponse.EnsureSuccessStatusCode(); $decryptedBytes = $encryptedResponse.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() } finally { $encryptedResponse.Dispose(); $encryptedRequest.Dispose() }
    Assert-True ([Text.Encoding]::UTF8.GetString($decryptedBytes) -eq 'FileCenter frontend integration sample.') 'Legacy encrypted files download unchanged'
    $fields.json = 'false'
    $resultHtml = Post-Form ($baseUrl + '/Uploader/Upload') $fields $true
    Assert-True ($resultHtml.Contains('data-copy-target="textbody"') -and $resultHtml.Contains('language-json')) 'Upload result renders copy action and JSON'
    $createForm = Get-Html '/u/'
    Assert-True ($createForm -notmatch 'name="(email|urlhint|veryshort|log)"' -and $createForm.Contains('data-submit-progress=')) 'Receive form hides retired controls and prepares visible creation progress'
    $createToken = [Net.WebUtility]::HtmlDecode([regex]::Match($createForm, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    $guestHtml = Post-Form ($baseUrl + '/u/Create') @{ auth = 'false'; days = '1'; log = 'false'; veryshort = 'true'; email = 'unused@example.invalid'; urlhint = 'obsolete-receiver'; __RequestVerificationToken = $createToken }
    $json = [regex]::Match($guestHtml, '<code class="language-json">([\s\S]*?)</code>').Groups[1].Value
    $guest = [Net.WebUtility]::HtmlDecode($json) | ConvertFrom-Json
    Assert-True ($guest.GeneratedUrlUploadDir -like "$baseUrl/u/*") 'Guest area created with a local upload URL'
    Assert-True ($guest.GeneratedInboxUploadPassword.Length -eq 24 -and $guest.GeneratedUrlDir -match '_[a-z0-9]{16}/$') 'Retired receive fields do not change invites'
    $guestForm = $http.GetStringAsync($guest.GeneratedUrlUploadDir).GetAwaiter().GetResult()
    Assert-True ($guestForm -notmatch 'data-vv-app-launcher|app-launcher-standard\.js') 'Guest upload does not render the app launcher even with an existing login'
    Assert-True ($guestForm.Contains('data-upload-input')) 'Guest upload form renders shared file selector'
    $guestResult = Post-Form $guest.GeneratedUrlUploadDir @{ json = 'false'; getfile = 'false'; getdir = 'false' } $true
    Assert-True ($guestResult.Contains('data-copy-target="textbody"')) 'Guest upload result renders'

    $overwritten = Post-Form $guest.GeneratedUrlUploadDir @{ json = 'true'; getfile = 'false'; getdir = 'false' } $true | ConvertFrom-Json
    $withoutOwnerCredentials = $http.GetAsync($overwritten.GeneratedUrlFirstFileDirect).GetAwaiter().GetResult()
    try { Assert-True ([int]$withoutOwnerCredentials.StatusCode -eq 401) 'A receive invitation does not grant access to uploaded files' }
    finally { $withoutOwnerCredentials.Dispose() }
    $ownerDownload = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get, $overwritten.GeneratedUrlFirstFileDirect)
    $ownerCredentials = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($guest.GeneratedUserName + ':' + $guest.GeneratedPassword))
    $ownerDownload.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Basic', $ownerCredentials)
    $ownerResponse = $http.SendAsync($ownerDownload).GetAwaiter().GetResult()
    try { [void]$ownerResponse.EnsureSuccessStatusCode(); $overwrittenBytes = $ownerResponse.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() }
    finally { $ownerResponse.Dispose(); $ownerDownload.Dispose() }
    Assert-True ([Text.Encoding]::UTF8.GetString($overwrittenBytes) -eq 'FileCenter frontend integration sample.') 'Legacy overwrite and history rotation preserve the uploaded file'

    [void]$http.GetStringAsync($result.GeneratedUrlDownloadInviteWithCode).GetAwaiter().GetResult()
    $urlList = Get-Html '/urls'
    Assert-True ((Get-Html '/delete/').Contains('<h1>URL 管理</h1>')) 'Previous delete URL redirects to URL management'
    $ownedRow = [regex]::Matches([Net.WebUtility]::HtmlDecode($urlList), '<tr>[\s\S]*?</tr>') | Where-Object { $_.Value.Contains($result.GeneratedUrlDownloadInviteWithCode) } | Select-Object -First 1
    $removePath = [regex]::Match($ownedRow.Value, '/urls/send/[a-f0-9-]+').Value
    Assert-True ([bool]$removePath) 'URL management lists the send link for its signed-in owner'
    [void](Post-Form ($baseUrl + $removePath) @{ confirmed = 'true' } $false 400)
    $deleteForm = Get-Html $removePath
    $token = [Net.WebUtility]::HtmlDecode([regex]::Match($deleteForm, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    Assert-True (-not [string]::IsNullOrEmpty($token)) 'Delete form includes antiforgery token'
    [void](Post-Form ($baseUrl + $removePath) @{ __RequestVerificationToken = $token } $false 400)
    $deleted = Post-Form ($baseUrl + $removePath) @{ confirmed = 'true'; __RequestVerificationToken = $token }
    Assert-True (!$deleted.Contains($removePath)) 'Confirmed deletion removes the link from URL management'
    $download = $http.GetAsync($result.GeneratedUrlFirstFileDirect).GetAwaiter().GetResult()
    try { Assert-True (-not $download.IsSuccessStatusCode) 'Deleted URL rejects downloads' }
    finally { $download.Dispose() }
    if (!$Serve) {
        $receiveRow = [regex]::Matches([Net.WebUtility]::HtmlDecode($deleted), '<tr>[\s\S]*?</tr>') | Where-Object { $_.Value.Contains($guest.GeneratedUrlUploadDir) } | Select-Object -First 1
        $receiveRemove = [regex]::Match($receiveRow.Value, '/urls/receive/[a-f0-9-]+').Value
        Assert-True ([bool]$receiveRemove) 'URL management lists the receive link for its owner'
        $receiveConfirmation = Get-Html $receiveRemove
        $receiveToken = [Net.WebUtility]::HtmlDecode([regex]::Match($receiveConfirmation, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
        [void](Post-Form ($baseUrl + $receiveRemove) @{ confirmed='true'; __RequestVerificationToken=$receiveToken })
        $closedReceipt = $http.GetAsync($guest.GeneratedUrlUploadDir).GetAwaiter().GetResult()
        try { Assert-True ([int]$closedReceipt.StatusCode -eq 404) 'Deleting a receive URL closes its box and guest link' }
        finally { $closedReceipt.Dispose() }
    }
    & (Join-Path $PSScriptRoot 'drive-smoke.ps1') -BaseUrl $baseUrl -RuntimeRoot $runtimeRoot
    if ($Serve) {
        @{ BaseUrl = $baseUrl; RuntimeRoot = $runtimeRoot; GuestUrl = $guest.GeneratedUrlUploadDir } | ConvertTo-Json | Set-Content (Join-Path $repoRoot 'TestResults/manual-session.json') -Encoding UTF8
        Write-Output "Demo server ready: $baseUrl (stop by creating TestResults/stop-manual)"
        while (-not (Test-Path (Join-Path $repoRoot 'TestResults/stop-manual')) -and -not $process.HasExited) { Start-Sleep -Milliseconds 500 }
    }
    if ($ManagedHost) {
        Assert-True (-not $process.HasExited) 'Managed host remains running without stdin'
        $process.Kill(); $process.WaitForExit()
    } else {
        $process.StandardInput.WriteLine('')
        Assert-True ($process.WaitForExit(10000)) 'Server stops on Enter'
        Assert-True ($process.ExitCode -eq 0) 'Server exits successfully'
    }
    Assert-True (-not $stdout.Result.Contains('Task exception:')) 'No background task exceptions during startup or workflows'
}
finally {
    if ($process.Id -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    if ($stdout) { [IO.File]::WriteAllText((Join-Path $testRoot 'stdout.log'), $stdout.Result) }
    if ($stderr) { [IO.File]::WriteAllText((Join-Path $testRoot 'stderr.log'), $stderr.Result) }
    $http.Dispose()
    $process.Dispose()
}
