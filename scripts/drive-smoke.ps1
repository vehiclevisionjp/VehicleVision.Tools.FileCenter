# Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
# SPDX-License-Identifier: Apache-2.0

[CmdletBinding()]
param([Parameter(Mandatory)][string]$BaseUrl, [Parameter(Mandatory)][string]$RuntimeRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
Add-Type -AssemblyName System.IO.Compression
function New-Client {
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.CookieContainer = [Net.CookieContainer]::new()
    $handler.AllowAutoRedirect = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(30)
    return $client
}
function Check([bool]$Ok, [string]$Message) {
    if (-not $Ok) { throw "Drive smoke failed: $Message" }
    Write-Output "PASS $Message"
}
function Follow-Redirect($Client, $Response) {
    for ($hop = 0; $hop -lt 8 -and [int]$Response.StatusCode -ge 300 -and [int]$Response.StatusCode -lt 400; $hop++) {
        $next = [Uri]::new($Response.RequestMessage.RequestUri, $Response.Headers.Location)
        $Response.Dispose()
        $Response = $Client.GetAsync($next).GetAwaiter().GetResult()
    }
    return $Response
}
function Read-Page($Client, [string]$Route, [int]$Status = 200) {
    $response = $Client.GetAsync($BaseUrl + $Route).GetAwaiter().GetResult()
    $response = Follow-Redirect $Client $response
    try {
        if ([int]$response.StatusCode -ne $Status) { throw "GET workflow returned $([int]$response.StatusCode), expected $Status" }
        return $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    } finally { $response.Dispose() }
}
function Token([string]$Html) {
    $value = [Net.WebUtility]::HtmlDecode([regex]::Match($Html, 'name="__RequestVerificationToken"[^>]*value="([^"]+)"').Groups[1].Value)
    if (-not $value) { throw 'Missing CSRF token' }
    return $value
}
function Send-Page($Client, [string]$Route, [hashtable]$Fields, [string]$Html, [object[]]$Files = @(), [int]$Status = 200, [switch]$WithoutToken, [switch]$NoRedirect) {
    $form = [Net.Http.MultipartFormDataContent]::new()
    try {
        if (-not $WithoutToken) { $form.Add([Net.Http.StringContent]::new((Token $Html)), '__RequestVerificationToken') }
        foreach ($key in $Fields.Keys) { foreach ($value in @($Fields[$key])) { $form.Add([Net.Http.StringContent]::new([string]$value), $key) } }
        foreach ($file in $Files) { $form.Add([Net.Http.ByteArrayContent]::new([Text.Encoding]::UTF8.GetBytes($file.Text)), $file.Field, $file.Name) }
        $response = $Client.PostAsync($BaseUrl + $Route, $form).GetAwaiter().GetResult()
        if (!$NoRedirect) { $response = Follow-Redirect $Client $response }
        try {
            if ([int]$response.StatusCode -ne $Status) { throw "POST $($Route.Split('?')[0].Split('/')[1..2] -join '/') workflow returned $([int]$response.StatusCode), expected $Status" }
            $bytes = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            return @{ Html = [Text.Encoding]::UTF8.GetString($bytes); Bytes = $bytes; Url = $response.RequestMessage.RequestUri.AbsolutePath; Location = $response.Headers.Location }
        } finally { $response.Dispose() }
    } finally { $form.Dispose() }
}
function Node-Ids([string]$Html) { return ,@([regex]::Matches($Html, 'name="ids" value="([^"]+)"') | ForEach-Object { $_.Groups[1].Value }) }
function Zip-Names([byte[]]$Bytes) {
    $stream = [IO.MemoryStream]::new($Bytes, $false)
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
    try { return @($zip.Entries | ForEach-Object { $_.FullName }) } finally { $zip.Dispose(); $stream.Dispose() }
}
$admin = New-Client; $reader = New-Client; $guest = New-Client
try {
    $credentials = Get-Content -LiteralPath (Join-Path $RuntimeRoot 'Local/App_VehicleVision.Internal.FileCenter/Config/Identity/InitialAdministrator.json') -Raw | ConvertFrom-Json
    $notFound = [Net.WebUtility]::HtmlDecode((Read-Page $guest '/not-registered-for-ui-check' 404))
    Check ($notFound.Contains('class="vv-state"') -and $notFound.Contains('ページが見つかりません') -and
        $notFound.Contains('URLを確認するか、vFileCenter のトップから開き直してください。') -and $notFound.Contains('トップに戻る')) 'Unregistered URLs render the common 404 state'
    foreach ($path in @('/', '/u/', '/Explorer', '/Uploader')) {
        $request = $guest.GetAsync($BaseUrl + $path + '?resume=transfer').GetAwaiter().GetResult()
        try {
            $redirect = [Uri]::new([Uri]$BaseUrl, $request.Headers.Location)
            Check ([int]$request.StatusCode -eq 302 -and $redirect.AbsolutePath -eq '/Account/Login' -and
                [Uri]::UnescapeDataString($redirect.Query) -eq ('?ReturnUrl=' + $path + '?resume=transfer')) "Signed-out transfer page $path preserves the return URL"
        } finally { $request.Dispose() }
        $html = [Net.WebUtility]::HtmlDecode((Read-Page $guest ($path + '?resume=transfer')))
        Check ($html.Contains('id="login-title">ログイン') -and !$html.Contains('vv-header-account')) "Path $path uses the normal, focused vFileCenter sign-in"
        $expectedNext = switch ($path) {
            '/Uploader' { 'ファイルを送る' }
            '/u/' { 'ファイルを受け取る' }
        }
        if ($expectedNext) {
            Check ($html.Contains("ログイン後に「$expectedNext」を開きます。")) "Sign-in identifies the transfer page opened from $path"
        } else {
            Check (!$html.Contains('ログイン後に「共有エクスプローラー」を開きます。')) "Explorer sign-in from $path omits the redundant destination message"
        }
    }
    [void](Send-Page $guest '/u/Create' @{} '' -Status 401 -WithoutToken)
    [void](Send-Page $guest '/Uploader/Upload' @{} '' -Status 401 -WithoutToken)
    $login = Read-Page $admin '/Account/Login'
    $signed = Send-Page $admin '/Account/Login' @{ UserName = $credentials.UserName; Password = $credentials.Password; ReturnUrl = '/Explorer' } $login
    Check ($signed.Url -eq '/Explorer') 'Local administrator signs in with a server-side session'
    $explorerHomeHtml = [Net.WebUtility]::HtmlDecode((Read-Page $admin '/'))
    Check ($explorerHomeHtml.Contains('<h1>共有エクスプローラー</h1>') -and $explorerHomeHtml.Contains('href="/Uploader"')) 'The root opens the explorer and links to the separate send page'
    $alreadySignedIn = $admin.GetAsync($BaseUrl + '/Account/Login?ReturnUrl=%2Fu%2F%3Fresume%3Dtransfer').GetAwaiter().GetResult()
    try {
        $destination = [Uri]::new([Uri]$BaseUrl, $alreadySignedIn.Headers.Location)
        Check ([int]$alreadySignedIn.StatusCode -eq 302 -and $destination.PathAndQuery -eq '/u/?resume=transfer') 'An active session skips sign-in and keeps the transfer URL'
    } finally { $alreadySignedIn.Dispose() }
    [void](Send-Page $admin '/Explorer/CreateSite' @{ name = 'csrf-rejected' } $signed.Html -Status 400 -WithoutToken)
    Check (!$signed.Html.Contains('name="allowFolderCreation"')) 'Create site has no folder creation option'
    $site = Send-Page $admin '/Explorer/CreateSite' @{ name = 'プロジェクト共有' } $signed.Html
    $siteId = $site.Url.Split('/')[-1]; $siteRoute = '/Explorer/Site/' + $siteId
    $renameSiteRoute = "/Explorer/RenameSite/$siteId"
    Check ($site.Html.Contains('target: #drive-rename-site') -and $site.Html.Contains("/Explorer/DeleteSite/$siteId") -and $site.Html.Contains('id="drive-share-trigger"')) 'Site heading gives owners access to share, rename and delete'
    $site = Send-Page $admin "/Explorer/Folder/$siteId" @{ name = '設計資料' } $site.Html
    $folderId = (Node-Ids $site.Html)[0]
    $site = Send-Page $admin "/Explorer/Folder/$siteId" @{ name = '設計資料' } $site.Html
    Check ((Node-Ids $site.Html).Count -eq 2) 'Duplicate folder names have independent identities'
    $nested = Send-Page $admin "/Explorer/Upload/$siteId" @{ folderId = $folderId } $site.Html @(@{Field='files'; Name='sample.txt'; Text='Shared explorer integration sample.'})
    $fileId = (Node-Ids $nested.Html)[0]
    $renamed = Send-Page $admin $renameSiteRoute @{name='名前変更済み';folderId=$folderId} $nested.Html
    $renamedHtml = [Net.WebUtility]::HtmlDecode($renamed.Html)
    Check ($renamed.Url -eq $siteRoute -and $renamedHtml.Contains('<h1>名前変更済み</h1>') -and $renamed.Html.Contains('data-node-name="sample.txt"')) 'Renaming a site returns to the open folder'
    $folderConfirmation = Read-Page $admin "/Explorer/DeleteSite/${siteId}?folderId=$folderId"
    Check ($folderConfirmation.Contains("${siteRoute}?folderId=$folderId")) 'Cancelling site deletion returns to the open folder'
    Check ((Read-Page $admin "/Explorer/File/$fileId") -eq 'Shared explorer integration sample.') 'Nested uploaded files download unchanged'
    $siteHtml = Read-Page $admin $siteRoute
    [void](Send-Page $admin "/Explorer/Upload/$siteId" @{folderId='invalid-guid'} $siteHtml @(@{Field='files';Name='invalid.txt';Text='blocked'}) -Status 400)
    $site = Send-Page $admin "/Explorer/Upload/$siteId" @{} $siteHtml @(@{Field='files';Name='same.txt';Text='one'},@{Field='files';Name='same.txt';Text='two'})
    $allIds = Node-Ids $site.Html
    $download = Send-Page $admin "/Explorer/Download/$siteId" @{ ids = $allIds } $site.Html
    $names = Zip-Names $download.Bytes
    Check ($names.Count -eq 5 -and ($names | Select-Object -Unique).Count -eq 5 -and ($names -match 'sample.txt').Count -eq 1) 'Multiple selection ZIP preserves nested files, empty folders and duplicate names'
    $download = Send-Page $admin "/Explorer/Download/$siteId" @{ ids = $folderId } $site.Html
    Check ((Zip-Names $download.Bytes).Count -eq 2) 'A folder downloads as ZIP'
    $deleted = Send-Page $admin "/Explorer/Delete/$siteId" @{ ids = $folderId } $site.Html
    [void](Read-Page $admin "/Explorer/File/$fileId" 404)
    $trash = Read-Page $admin ($siteRoute + '?trash=true')
    [void](Send-Page $admin "/Explorer/Restore/$siteId" @{ nodeId = $folderId } $trash)
    Check ((Read-Page $admin "/Explorer/File/$fileId") -eq 'Shared explorer integration sample.') 'Trash blocks descendant downloads and restore returns access'

    # No credentials are printed, stored in source, or rendered in the preview.
    $randomBytes = [byte[]]::new(24); $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($randomBytes) } finally { $random.Dispose() }
    $password = [Convert]::ToBase64String($randomBytes) + 'aA1!'
    $csv = "userName,email,displayName,password,groups,requireTotp`nreader,reader@example.test,共有メンバー,$password,開発チーム,false"
    $importForm = Read-Page $admin '/AccountImport'
    $preview = Send-Page $admin '/AccountImport/Preview' @{} $importForm @(@{ Field='csv'; Name='accounts.csv'; Text=$csv })
    Check ($preview.Html.Contains('action="/AccountImport/Apply"') -and -not $preview.Html.Contains($password)) 'CSV preview validates accounts without exposing passwords'
    $jobId = [regex]::Match($preview.Html, 'name="id" value="([^"]+)"').Groups[1].Value
    [void](Send-Page $admin '/AccountImport/Apply' @{ id = $jobId } $preview.Html)
    $groups = Read-Page $admin '/Administration/Groups'
    $userId = [regex]::Match($groups, '<option value="([^"]+)">[^<]*reader[^<]*</option>').Groups[1].Value
    $groupId = [regex]::Match($groups, 'name="groupId" value="([^"]+)"').Groups[1].Value
    Check ([bool]$userId -and [bool]$groupId) 'CSV application creates accounts and group membership'
    $sharing = Read-Page $admin "/Explorer/Sharing/${siteId}?folderId=$folderId&q=sample"
    Check ($sharing.Contains('id="drive-sharing"') -and $sharing.Contains('data-node-name="sample.txt"')) 'Sharing opens over the current folder'
    $sharing = Send-Page $admin "/Explorer/Grant/$siteId" @{ userId=$userId;permission='1';folderId=$folderId;q='sample' } $sharing
    $sharedFolder = [Net.WebUtility]::HtmlDecode($sharing.Html)
    Check ($sharing.Url -eq "/Explorer/Sharing/$siteId" -and $sharedFolder.Contains("data-drive-sharing-return=""${siteRoute}?folderId=$folderId&q=sample""") -and $sharing.Html.Contains('data-node-name="sample.txt"')) 'Saving sharing opens the modal again over the original folder and filter'
    $login = Read-Page $reader '/Account/Login'
    [void](Send-Page $reader '/Account/Login' @{ UserName='reader';Password=$password;ReturnUrl=$siteRoute } $login)
    $readerPage = Read-Page $reader $siteRoute
    Check (!$readerPage.Contains('id="drive-folder"') -and !$readerPage.Contains($renameSiteRoute)) 'Read-only visitors do not see create or rename actions'
    Check (!$readerPage.Contains('id="drive-share-trigger"')) 'Read-only visitors do not see the sharing action'
    [void](Read-Page $reader "/Explorer/Sharing/$siteId" 404)
    [void](Send-Page $reader $renameSiteRoute @{name='denied'} $readerPage -Status 404)
    [void](Send-Page $reader "/Explorer/Folder/$siteId" @{ name='denied' } $readerPage -Status 404)
    [void](Read-Page $reader '/Administration' 403)
    [void](Read-Page $reader '/AccountImport' 403)
    Check ((Read-Page $reader "/Explorer/File/$fileId") -eq 'Shared explorer integration sample.') 'A read-only member downloads but cannot edit or administer'
    $grantId = [regex]::Match($sharing.Html, 'name="grantId" value="([^"]+)"').Groups[1].Value
    $sharing = Send-Page $admin "/Explorer/Revoke/$siteId" @{ grantId=$grantId } $sharing.Html
    [void](Read-Page $reader $siteRoute 404)
    $sharing = Send-Page $admin "/Explorer/Grant/$siteId" @{ groupId=$groupId;permission='3' } $sharing.Html
    [void](Read-Page $reader "/Explorer/Sharing/$siteId")
    [void](Send-Page $admin '/Administration/Member' @{groupId=$groupId;userId=$userId;remove='true'} $groups)
    [void](Read-Page $reader $siteRoute 404)
    Check $true 'User revocation and group membership removal take effect immediately'

    $everyoneForm = [regex]::Match($sharing.Html, '<form[^>]*aria-describedby="everyone-help"[\s\S]*?</form>').Value
    $everyoneGroup = [regex]::Match($everyoneForm, 'name="groupId" value="([^"]+)"').Groups[1].Value
    Check ([bool]$everyoneGroup) 'The sharing page offers everyone without selecting accounts'
    $sharing = Send-Page $admin "/Explorer/Grant/$siteId" @{groupId=$everyoneGroup;permission='1'} $sharing.Html
    $readerPage = Read-Page $reader $siteRoute
    [void](Send-Page $reader "/Explorer/Folder/$siteId" @{name='denied-by-everyone-read'} $readerPage -Status 404)
    Check ((Read-Page $guest $siteRoute).Contains('name="UserName"')) 'Everyone does not grant anonymous access'
    $sharing = Send-Page $admin "/Explorer/Grant/$siteId" @{groupId=$everyoneGroup;permission='2'} $sharing.Html
    $readerPage = Read-Page $reader $siteRoute
    $folderByEveryone = Send-Page $reader "/Explorer/Folder/$siteId" @{name='everyone-editor-folder'} $readerPage
    Check ($folderByEveryone.Html.Contains('everyone-editor-folder')) 'Updated everyone permission lets an existing unassigned account edit'
    $everyoneRow = [regex]::Match([Net.WebUtility]::HtmlDecode($sharing.Html), '<tr><td>全員</td>[\s\S]*?</tr>').Value
    $everyoneGrant = [regex]::Match($everyoneRow, 'name="grantId" value="([^"]+)"').Groups[1].Value
    Check ([bool]$everyoneGrant) 'Everyone shares use the normal revocation control'
    $sharing = Send-Page $admin "/Explorer/Revoke/$siteId" @{grantId=$everyoneGrant} $sharing.Html
    [void](Read-Page $reader $siteRoute 404)
    Check $true 'Revoking everyone takes effect immediately'

    $sharing = Send-Page $admin "/Explorer/GuestLink/$siteId" @{enable='true';days='1'} $sharing.Html
    $guestRoute = [regex]::Match($sharing.Html, '/Guest/[a-f0-9-]+/[A-Za-z0-9]+').Value
    $guestPage = Read-Page $guest $guestRoute
    [void](Send-Page $guest $guestRoute @{} $guestPage @(@{Field='files';Name='guest.txt';Text='Guest contribution'}))
    $siteHtml = Read-Page $admin $siteRoute
    Check ($siteHtml.Contains('guest.txt')) 'Guest uploads appear in the authenticated shared explorer'
    $sharing = Send-Page $admin "/Explorer/GuestLink/$siteId" @{enable='true';days='1'} $sharing.Html
    [void](Read-Page $guest $guestRoute 404)
    $guestRoute = [regex]::Match($sharing.Html, '/Guest/[a-f0-9-]+/[A-Za-z0-9]+').Value
    Check (!$sharing.Html.Contains('name="allowFolderCreation"') -and $sharing.Html.Contains('id="drive-sharing-title"')) 'Sharing opens without a folder creation option'
    $guestPage = Read-Page $guest $guestRoute
    Check ($guestPage.Contains('name="folderName"')) 'The guest upload page offers an optional folder'
    [void](Send-Page $guest $guestRoute @{folderName='guest-folder'} $guestPage @(@{Field='files';Name='guest.txt';Text='Guest contribution with a folder'}))
    Check ((Read-Page $admin $siteRoute).Contains('data-node-name="guest-folder"')) 'A valid guest link can upload to a new folder'
    [void](Send-Page $admin "/Explorer/GuestLink/$siteId" @{enable='false';days='1'} $sharing.Html)
    [void](Read-Page $guest $guestRoute 404)
    Check $true 'Guest link rotation and revocation invalidate the old URL'

    # A signed-in legacy inbox is also visible to the owner's co-managers.
    $siteLinkPattern = '/Explorer/Site/([a-f0-9-]+)'
    $existingSiteIds = @([regex]::Matches((Read-Page $admin '/Explorer'), $siteLinkPattern) | ForEach-Object { $_.Groups[1].Value })
    $legacyForm = Read-Page $admin '/u/'
    $legacyCreated = Send-Page $admin '/u/Create' @{auth='false';days='1';log='true';inboxForcePrefixYymmdd='true'} $legacyForm
    $sites = Read-Page $admin '/Explorer'
    Check ([Net.WebUtility]::HtmlDecode($sites).Contains('ゲスト領域 ')) 'Authenticated legacy guest areas are listed for shared management'
    $newSiteIds = @([regex]::Matches($sites, $siteLinkPattern) | ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -notin $existingSiteIds } | Select-Object -Unique)
    Check ($newSiteIds.Count -eq 1) 'Inbox creation adds exactly one site for its owner'
    $legacySiteId = $newSiteIds[0]
    $legacySharing = Read-Page $admin "/Explorer/Sharing/$legacySiteId"
    [void](Send-Page $admin '/Administration/Member' @{groupId=$groupId;userId=$userId;remove='false'} (Read-Page $admin '/Administration/Groups'))
    $legacySharing = Send-Page $admin "/Explorer/Grant/$legacySiteId" @{groupId=$groupId;permission='3'} $legacySharing
    [void](Read-Page $reader "/Explorer/Sharing/$legacySiteId")
    $coManagedSite = Read-Page $reader "/Explorer/Site/$legacySiteId"
    Check ($coManagedSite.Contains('target: #drive-rename-site')) 'Co-managers see the site rename action'
    [void](Send-Page $reader "/Explorer/RenameSite/$legacySiteId" @{name='共同管理ゲスト'} $coManagedSite)
    $json = [regex]::Match($legacyCreated.Html, '<code class="language-json">([\s\S]*?)</code>').Groups[1].Value
    $legacyResult = [Net.WebUtility]::HtmlDecode($json) | ConvertFrom-Json
    $legacyRoute = ([Uri]$legacyResult.GeneratedUrlUploadDir).AbsolutePath
    $legacyInvite = ([Uri]$legacyResult.GeneratedUrlUploadInvite).AbsolutePath
    $legacyCodeForm = Read-Page $guest $legacyInvite
    Check ($legacyCodeForm.Contains('id="invitation-code"') -and !$legacyCodeForm.Contains('data-upload-input')) 'Receive invitation without a code prompts the guest'
    Check ($legacyCodeForm.Contains('id="invitation-title"') -and !$legacyCodeForm.Contains('vv-header-account') -and !$legacyCodeForm.Contains('id="login-title"')) 'The guest invite shows only its own access form'
    $wrongInvitation = Send-Page $guest $legacyInvite @{code='wrong-invite'} $legacyCodeForm
    Check (!$wrongInvitation.Html.Contains('data-upload-input')) 'Incorrect receive invitation does not unlock uploads'
    [void](Read-Page $guest ($legacyInvite + 'wrong-invite/') 404)
    [void](Send-Page $guest ($legacyInvite + 'wrong-invite/') @{} '' @(@{Field='file';Name='blocked.txt';Text='blocked'}) -Status 404 -WithoutToken)
    $authorizedInvitation = Send-Page $guest $legacyInvite @{code=$legacyResult.GeneratedInboxUploadPassword} $legacyCodeForm
    Check ($authorizedInvitation.Url -eq $legacyRoute -and $authorizedInvitation.Html.Contains('data-upload-input')) 'Correct separately entered receive invitation opens the guest upload form'
    $legacyUploadForm = Read-Page $guest $legacyRoute
    Check ($legacyUploadForm.Contains('name="dirname_1"')) 'The legacy guest upload page offers an optional folder'
    [void](Send-Page $guest $legacyRoute @{dirname_1='legacy-folder';json='true';getdir='false';getfile='false'} $legacyUploadForm @(@{Field='file_1';Name='legacy.txt';Text='Legacy guest contribution'}))
    Check $true 'Legacy guest areas support group co-management and folder uploads'
    $settingsHtml = Read-Page $admin '/AppSettings'
    $settingsForm = [regex]::Match($settingsHtml, '<form data-submit-once[\s\S]*?</form>').Value
    $settingsFields = @{}
    foreach ($inputTag in [regex]::Matches($settingsForm, '<input\b[^>]*>')) {
        $fieldName = [regex]::Match($inputTag.Value, '\bname="([^"]+)"').Groups[1].Value
        if (-not $fieldName -or $fieldName -eq '__RequestVerificationToken') { continue }
        if ($inputTag.Value -match 'type="checkbox"' -and $inputTag.Value -notmatch '\bchecked') { continue }
        if (-not $settingsFields.ContainsKey($fieldName)) { $settingsFields[$fieldName] = [Net.WebUtility]::HtmlDecode([regex]::Match($inputTag.Value, '\bvalue="([^"]*)"').Groups[1].Value) }
    }
    $settingsFields.PIN = [Guid]::NewGuid().ToString('N')
    [void](Send-Page $admin '/AppSettings' $settingsFields $settingsHtml)
    $pinForm = Read-Page $admin '/Uploader'
    Check ($pinForm.Contains('id="PIN"')) 'The original simple PIN gate remains active'
    $wrongPin = Send-Page $admin '/Uploader/PIN' @{pin='wrong-pin'} $pinForm
    Check (-not $wrongPin.Html.Contains('data-upload-input')) 'An incorrect PIN cannot open the uploader'
    $rightPin = Send-Page $admin '/Uploader/PIN' @{pin=$settingsFields.PIN} $pinForm
    Check ($rightPin.Url -eq '/Uploader' -and $rightPin.Html.Contains('data-upload-input') -and ((Read-Page $admin '/u/') -match 'action="/u/create/?"')) 'A signed-in user with the correct PIN returns to the send form and can open the receive form'
    Check ((Read-Page $guest '/Explorer').Contains('name="UserName"')) 'Invitation access does not sign into the shared explorer'
    $settingsFields.PIN = ''
    [void](Send-Page $admin '/AppSettings' $settingsFields (Read-Page $admin '/AppSettings'))

    $deleteLegacy = "/Explorer/DeleteSite/$legacySiteId"
    $coManager = Read-Page $reader "/Explorer/Site/$legacySiteId"
    Check (!$coManager.Contains($deleteLegacy)) 'Co-managers cannot see the site deletion control'
    [void](Read-Page $reader $deleteLegacy 404)
    [void](Send-Page $reader $deleteLegacy @{confirmed='true'} $coManager -Status 404)
    $ownerSite = Read-Page $admin "/Explorer/Site/$legacySiteId"
    Check ($ownerSite.Contains($deleteLegacy)) 'The site heading links to deletion confirmation for the owner'
    $confirmation = [Net.WebUtility]::HtmlDecode((Read-Page $admin $deleteLegacy))
    Check ($confirmation.Contains('id="delete-site-title"') -and $confirmation.Contains('共同管理ゲスト') -and $confirmation.Contains('キャンセル')) 'Site deletion confirms the exact site and offers cancellation'
    [void](Send-Page $admin $deleteLegacy @{} $confirmation -Status 400)
    [void](Send-Page $admin $deleteLegacy @{confirmed='true'} $confirmation -Status 400 -WithoutToken)
    [void](Read-Page $guest $legacyRoute)
    $legacyDownloadPath = ([Uri]$legacyResult.GeneratedUrlDir).AbsolutePath
    [void](Read-Page $guest $legacyDownloadPath)
    $closed = Send-Page $admin $deleteLegacy @{confirmed='true'} $confirmation
    Check ($closed.Url -eq '/' -and !$closed.Html.Contains("/Explorer/Site/$legacySiteId")) 'Confirmed deletion returns to the site list and removes the site'
    [void](Read-Page $reader "/Explorer/Site/$legacySiteId" 404)
    [void](Read-Page $guest $legacyInvite 404)
    [void](Read-Page $guest $legacyRoute 404)
    [void](Send-Page $guest $legacyRoute @{} $legacyUploadForm @(@{Field='file_1';Name='closed.txt';Text='blocked'}) -Status 404)
    [void](Read-Page $guest $legacyDownloadPath 404)
    Check $true 'Deletion blocks old legacy invitations, uploads and downloads'

    $shared = Send-Page $admin "/Explorer/GuestLink/$siteId" @{enable='true';days='1'} (Read-Page $admin "/Explorer/Sharing/$siteId")
    $oldGuestLink = [regex]::Match($shared.Html, '/Guest/[a-f0-9-]+/[A-Za-z0-9]+').Value
    $oldGuestForm = Read-Page $guest $oldGuestLink
    $deleteShared = "/Explorer/DeleteSite/$siteId"
    [void](Send-Page $admin $deleteShared @{confirmed='true'} (Read-Page $admin $deleteShared))
    [void](Read-Page $admin $siteRoute 404)
    [void](Read-Page $admin "/Explorer/File/$fileId" 404)
    [void](Read-Page $guest $oldGuestLink 404)
    [void](Send-Page $guest $oldGuestLink @{} $oldGuestForm @(@{Field='files';Name='closed.txt';Text='blocked'}) -Status 404)
    Check $true 'Deleting a shared site blocks its direct files and active guest link'

    $ownerUrls = Read-Page $admin '/urls'
    $ownerSend = [regex]::Match($ownerUrls, '/urls/send/[a-f0-9-]+').Value
    Check ([bool]$ownerSend -and !((Read-Page $reader '/urls').Contains($ownerSend))) 'URL management lists only transfers owned by the signed-in user'
    [void](Read-Page $reader $ownerSend 404)
    [void](Send-Page $reader $ownerSend @{confirmed='true'} (Read-Page $reader '/Explorer') -Status 404)

    $purgeSite = Send-Page $admin '/Explorer/CreateSite' @{name='ゴミ箱テスト'} (Read-Page $admin '/')
    $purgeId = $purgeSite.Url.Split('/')[-1]
    $purgeSiteRoute = "/Explorer/Site/$purgeId"
    $purgeTrashRoute = "/Explorer/PurgeTrash/$purgeId"
    $emptyTrashRoute = "/Explorer/EmptyTrash/$purgeId"
    $purgeFiles = Send-Page $admin "/Explorer/Upload/$purgeId" @{} $purgeSite.Html @(
        @{Field='files';Name='a.txt';Text='delete selected'},
        @{Field='files';Name='b.txt';Text='empty trash'},
        @{Field='files';Name='keep.txt';Text='keep active'}
    )
    $purgeFilesIds = Node-Ids $purgeFiles.Html
    [void](Send-Page $admin "/Explorer/Delete/$purgeId" @{ids=@($purgeFilesIds[0], $purgeFilesIds[1])} $purgeFiles.Html)
    $beforeRead = [DateTime]::UtcNow.AddHours(9).Date
    $purgePage = Read-Page $admin "$($purgeSiteRoute)?trash=true"
    $afterRead = [DateTime]::UtcNow.AddHours(9).Date
    Check ($purgePage.Contains($purgeTrashRoute) -and $purgePage.Contains($emptyTrashRoute) -and (Node-Ids $purgePage).Count -eq 2) 'Owners see selectable trash and both permanent deletion actions'
    $trashDate = [regex]::Match($purgePage, 'data-trash-date[^>]*>\s*<time datetime="([0-9-]+)"').Groups[1].Value
    $purgeDate = [regex]::Match($purgePage, 'data-trash-purge-date[^>]*>\s*<time datetime="([0-9-]+)"').Groups[1].Value
    Check ($trashDate -and $purgeDate -and !$purgeFiles.Html.Contains('data-trash-purge-date')) 'Trash dates are rendered for the trash list only'
    $dateCulture = [Globalization.CultureInfo]::InvariantCulture
    $trashDay = [DateTime]::ParseExact($trashDate, 'yyyy-MM-dd', $dateCulture)
    $purgeDay = [DateTime]::ParseExact($purgeDate, 'yyyy-MM-dd', $dateCulture)
    Check (($purgeDay - $trashDay).Days -eq 30) 'Displayed auto-deletion date is 30 days after the trash date'
    $countdown = [regex]::Match([Net.WebUtility]::HtmlDecode($purgePage), 'data-trash-purge-date[^>]*>\s*<time[^>]*>[^<]+</time>\s*<span[^>]*>（あと([0-9]+)日）</span>')
    Check ($countdown.Success -and ([int]$countdown.Groups[1].Value -in @(($purgeDay - $beforeRead).Days, ($purgeDay - $afterRead).Days))) 'Trash list shows the calendar days until the scheduled deletion date in Japan'
    [void](Send-Page $admin $purgeTrashRoute @{ids=$purgeFilesIds[0]} $purgePage -Status 400)
    [void](Send-Page $admin $emptyTrashRoute @{} $purgePage -Status 400)
    [void](Send-Page $admin $purgeTrashRoute @{ids=$purgeFilesIds[2];confirmed='true'} $purgePage -Status 404)
    $purgeSharing = Read-Page $admin "/Explorer/Sharing/$purgeId"
    [void](Send-Page $admin "/Explorer/Grant/$purgeId" @{userId=$userId;permission='2'} $purgeSharing)
    $editorTrash = Read-Page $reader "$($purgeSiteRoute)?trash=true"
    Check (!$editorTrash.Contains($emptyTrashRoute) -and (Node-Ids $editorTrash).Count -eq 0) 'Editors can view and restore trash without permanent deletion controls'
    [void](Send-Page $reader $purgeTrashRoute @{ids=$purgeFilesIds[0];confirmed='true'} $editorTrash -Status 404)
    [void](Send-Page $reader $emptyTrashRoute @{confirmed='true'} $editorTrash -Status 404)
    $purged = Send-Page $admin $purgeTrashRoute @{ids=$purgeFilesIds[0];confirmed='true'} $purgePage
    Check ((Node-Ids $purged.Html).Count -eq 1 -and $purged.Html.Contains('data-node-name="b.txt"')) 'Selected permanent deletion preserves unselected trash'
    [void](Send-Page $admin "/Explorer/Restore/$purgeId" @{nodeId=$purgeFilesIds[0]} $purged.Html -Status 404)
    $emptied = Send-Page $admin $emptyTrashRoute @{confirmed='true'} $purged.Html
    Check ((Node-Ids $emptied.Html).Count -eq 0 -and (Read-Page $admin "/Explorer/File/$($purgeFilesIds[2])") -eq 'keep active') 'Emptying the trash preserves active files'

    $logoutPage = Read-Page $reader '/Explorer'
    [void](Send-Page $reader '/Account/Logout' @{} '' -Status 400 -WithoutToken -NoRedirect)
    $signedOut = Send-Page $reader '/Account/Logout?returnUrl=%2FExplorer' @{} $logoutPage -Status 302 -NoRedirect
    Check ($signedOut.Location.AbsoluteUri -eq 'https://vhub.vehiclevision.jp/') 'Logout redirects to the fixed vHub destination'
    $afterLogout = $reader.GetAsync("$BaseUrl/Explorer").GetAwaiter().GetResult()
    try {
        Check ([int]$afterLogout.StatusCode -eq 302 -and $afterLogout.Headers.Location.OriginalString -match '/Account/Login\?') 'The signed-out session cannot open the explorer'
    } finally { $afterLogout.Dispose() }
    $staleLogout = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Post, "$BaseUrl/Account/Logout")
    try {
        $staleLogout.Headers.Accept.ParseAdd('text/html')
        $staleLogout.Headers.Add('Sec-Fetch-Site', 'same-origin')
        $staleResponse = $reader.SendAsync($staleLogout).GetAwaiter().GetResult()
        try {
            Check ([int]$staleResponse.StatusCode -eq 302 -and $staleResponse.Headers.Location.AbsoluteUri -eq 'https://vhub.vehiclevision.jp/') 'Browser logout after session loss redirects to vHub'
        } finally { $staleResponse.Dispose() }
    } finally { $staleLogout.Dispose() }
    [void](Send-Page $reader '/Account/Logout' @{} '' -Status 401 -WithoutToken -NoRedirect)
    Check $true 'Authenticated HTTP workflow checks completed'
} finally { $admin.Dispose(); $reader.Dispose(); $guest.Dispose() }
