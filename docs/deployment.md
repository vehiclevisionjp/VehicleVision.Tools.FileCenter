# 構成と運用

[ドキュメント一覧](README.md) / [導入確認・復元・障害対応](operations.md) / [Azure App Service・Blob](azure-storage.md)

## 初回起動と設定ファイル

実行時識別子は互換性のため `VehicleVision.Internal.FileCenter` を継続使用します。コードと製品名は `vFileCenter` です。以下の相対パスは、データルートを指定しない従来起動でのアプリ本体フォルダを基準にします。App Serviceや `--web` のデータ配置・ポートは [Azure向け手順](azure-storage.md) を参照してください。旧識別子・旧領域からの自動移行処理はありません。

| パス | 内容 |
| --- | --- |
| `Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json` | HTTP/HTTPSポート、公開範囲等のWebサーバー設定。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/FileCenter/Settings.json` | 既存ゲスト機能、PIN、アップロード上限、SMTP等。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/InitialAdministrator.json` | ユーザーが存在しない初回起動時に生成する管理者情報。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/Infrastructure.json` | DB・セッション・Local/Blobストレージ・Data Protection証明書。起動時に読みます。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/LocalPasswordAccess.json` | [拠点IP限定ID/PASSと信頼するプロキシ](local-password-access.md)。空・未設定は拒否。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/Authentication.json` | 最初の認証設定と、各ノードのSAML用PFX参照。 |
| `Local/App_VehicleVision.Internal.FileCenter/Drive.db` | 標準のSQLite DB。 |
| `Local/App_VehicleVision.Internal.FileCenter/PrivateFiles/` | 認証ユーザーの実ファイル。ファイル名は内部GUIDで管理。 |
| `Local/App_VehicleVision.Internal.FileCenter/PrivateTemp/` | 一時ZIP。ストリーム終了時に削除します。 |
| `Local/DataRoot/` | 従来ゲスト機能の保存領域（標準設定）。 |

最初は1ノードで起動し、`InitialAdministrator.json` のユーザーID・パスワードで `/Account/Login` から入ります。ユーザー名の標準値は `admin`、パスワードはランダム生成です。ログイン後はパスワードを変更し、TOTPも登録してください。初期情報は変更後に不要になったら削除し、設定ファイル・DB・実ファイルは実行アカウントと管理者にアクセスを限定します。`WebServer.json` の認証情報は新しい管理者ログインには使いません。

`/AppSettings`、`/Administration`、`/AccountImport` は管理者専用です。PINは従来の送信・ゲスト領域作成の簡易アクセス用で、共有エクスプローラーのアカウント認証とは別に残しています。

## DB・セッションの選択

`Infrastructure.json` は省略できます。標準はSQLite＋Inprocです。設定を変えるときはアプリを再起動してください。SQL Serverには新規の専用DBを用意します。初回にテーブルを作成します。既存DBのスキーマ更新・DB間のデータ移行を自動実行する機能はありません。

```json
{
  "DatabaseProvider": "SQLite",
  "DatabaseConnectionString": "",
  "SessionProvider": "Inproc"
}
```

Windows上のSQL Serverを統合認証で利用する例です。ホスト・DB名と実行アカウントのDB権限は環境に合わせて指定します。

```json
{
  "DatabaseProvider": "SqlServer",
  "DatabaseConnectionString": "Server=sql.example.internal;Database=filecenter;Integrated Security=true;Encrypt=true;TrustServerCertificate=false",
  "SessionProvider": "Redis",
  "RedisConfiguration": "redis.example.internal:6379,ssl=true",
  "RedisInstanceName": "VehicleVision.FileCenter:",
  "FileStoragePath": "D:/FileCenterShared/PrivateFiles",
  "DataProtectionCertificatePath": "D:/FileCenterSecrets/data-protection.pfx",
  "DataProtectionCertificatePassword": ""
}
```

DB権限は初期作成に必要な権限と通常運用時の権限を考慮して設定します。SQL ServerのTLS証明書を信頼できるように構成してください。PFXのパスワードやRedisの認証情報などは、実際の環境で設定します。上の例に実値は含めていません。

同名の環境変数がJSON設定より優先します。

| 環境変数 | 対応する設定 |
| --- | --- |
| `FILECENTER_DATABASE_PROVIDER` | `DatabaseProvider` (`SQLite` / `SqlServer`) |
| `FILECENTER_DATABASE_CONNECTION_STRING` | `DatabaseConnectionString` |
| `FILECENTER_SESSION_PROVIDER` | `SessionProvider` (`Inproc` / `Redis`) |
| `FILECENTER_REDIS_CONFIGURATION` | `RedisConfiguration`（StackExchange.Redis形式） |
| `FILECENTER_REDIS_INSTANCE_NAME` | `RedisInstanceName` |
| `FILECENTER_FILE_STORAGE_PATH` | `FileStoragePath`（Local方式） |
| `FILECENTER_FILE_STORAGE_PROVIDER` | `FileStorageProvider` (`Local` / `AzureBlob`) |
| `FILECENTER_TRASH_RETENTION_DAYS` | ゴミ箱の自動削除までの日数。既定は30日で、0は自動削除を無効にします。 |
| `FILECENTER_BLOB_SERVICE_URI` | `BlobServiceUri` |
| `FILECENTER_BLOB_CONTAINER_NAME` | `BlobContainerName`（既定 `filecenter`） |
| `FILECENTER_BLOB_PREFIX` | `BlobPrefix`（既定は空文字） |
| `FILECENTER_BLOB_CONNECTION_STRING` | `BlobConnectionString`（非空の場合、接続文字列認証を優先） |
| `FILECENTER_BLOB_MANAGED_IDENTITY_CLIENT_ID` | `BlobManagedIdentityClientId` |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_THUMBPRINT` | `DataProtectionCertificateThumbprint`（PFXパスと併用不可） |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_PATH` | `DataProtectionCertificatePath` |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_PASSWORD` | `DataProtectionCertificatePassword` |

`FILECENTER_DATA_ROOT` と `FILECENTER_LEGACY_STORAGE_PATH` はJSONの項目ではなく、絶対パスの環境変数です。Webホストのデータルートは [Azure向け手順](azure-storage.md) を参照してください。Blob方式は従来ゲスト機能と共有エクスプローラーの両方に適用されます。保存先を変えるだけでは既存ファイルは移行しません。

認証チケットもサーバー側ストアに保存します。Inprocではプロセス再起動でセッションが失われ、再ログインが必要です。Redisではチケットを共有し、ログアウトによる削除もノード間で反映します。

複数ノードでは、同一DB・Redis・プレフィックス・実ファイルの保存先を共有してください。Local方式では各ノードの `FileStoragePath` は同じ実体の共有ストレージを指す必要があります。Blob方式では同じコンテナーと接頭辞を指定します。従来ゲスト機能も複数ノードで提供する場合は、その `Local/DataRoot` 等の既存データ・設定も共有構成にする必要があります。Blobは従来ゲストのデータも保存しますが、設定ファイル・証明書は別に共有・配置が必要です。Redisを設定するだけではファイルや既存ゲスト設定は共有されません。

Data ProtectionのキーリングはDBに保存します。App Service以外のWindowsの単一ノード・Inprocでは標準でDPAPIを利用します。App Serviceでは証明書のPFXパスまたは拇印を必須とし、省略時は起動を拒否します。Redisや複数ノードでは共通のPFXとパスワードを各ノードに設定し、同じ証明書でキーを復号できるようにしてください。Redis利用時に証明書を省略するとキーリングはDB内で暗号化されません。秘密鍵は公開用の `wwwroot` に置かず、実行アカウントだけが読める場所に保管します。

Windowsの標準DPAPIは、キーを暗号化したWindowsアカウント・実行環境に依存します。別アカウント・別マシンへの復元では、DBをコピーするだけでは復号できない場合があります。初期導入時から復元先で利用可能なPFX方式を選び、別環境への復元を検証してください。既存キーをPFXへ自動で再暗号化する機能はありません。後からPFXを設定・交換しても、既存のDPAPIキーや旧証明書で保護したキーは自動変換されません。根拠は[Microsoftのキー暗号化仕様](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0)を参照してください。

## SAMLとGoogle Workspace

Google WorkspaceにはカスタムSAMLアプリとして接続します。OIDCやDirectory APIによるユーザー同期は実装していません。ユーザーは管理者が作成するかCSVで事前登録します。

設定項目とGoogle側の登録方法は [Google Workspace公式手順](https://knowledge.workspace.google.com/admin/apps/set-up-your-own-custom-saml-app) も参照してください。

1. vFileCenter を HTTPS で公開します。本番の Origin、SP Entity ID、ACS、開始 URL は [Azure 向け手順](azure-storage.md#公開-url-の設定例) を参考に、実際のドメインに合わせて設定します。
2. Google管理コンソールでカスタムSAMLアプリを作成し、GoogleのSSO URL・Entity ID・署名用公開証明書を取得します。
3. FileCenterの「認証設定」に、SP Entity ID、公開ベースURL、GoogleのIdP Issuer / Entity ID、SSO URL、署名証明書PEMを設定します。
4. Google側のACS URLを `https://公開ホスト/Saml/Acs`、Entity IDをFileCenterのSP Entity IDと一致させます。NameIDには対象ユーザーのプライマリメール等、安定した一意値を使います。ヘッダーにGoogle Workspaceの姓名を表示するには、名を `FirstName`、姓を `LastName` にマッピングします。姓名が揃ったSAMLログインでは姓・名の順に表示し、属性がない場合はアカウント名を表示します。
5. FileCenterのユーザー管理またはCSVの `samlSubject` に、Googleが送るNameIDを完全一致で登録します。Google Workspaceで利用者を限定する場合は、SAMLアプリのアクセスも対象ユーザーに割り当てます。
6. 初回の SAML ログインでユーザーを自動作成する機能（JIT）は既定で有効です。サンプルの許可ドメインを削除し、組織が管理するドメインだけを登録するか、自動作成を無効にしてから SAML を有効にしてください。Google側のNameIDにプライマリメールアドレスを使用してください。JITの有効状態と許可ドメインはvFileCenterの「認証設定」で変更できます。明示的に無効にした設定は維持されます。複数の許可ドメインはカンマで区切り、個別に完全一致で判定します。既存アカウントとのメール重複は管理者が確認してからNameIDを紐付けます。自動作成では管理者ロールや個別のグループを付与しません。「全員」に共有済みのサイトには既存の共有設定が適用されます。
7. Google側で対象ユーザーにアプリの利用を許可します。FileCenterのログイン画面から開始し、通常ユーザー・未登録ユーザー・TOTP必須ユーザーについて確認します。

SAML応答の署名、Issuer、Audience、ACS、要求ID、有効期限、ブラウザーとの対応、再利用を検証します。IdP証明書は管理者が設定した公開鍵に固定します。更新時は新しい証明書と有効期間を確認して設定を更新してください。IdP属性からの管理者権限・グループ自動付与は行いません。

メタデータは `/Saml/Metadata` です。vFileCenterから開始する通常ログインは、元のローカルURLとクエリへ戻ります。ログアウトはFileCenterのセッションのみを終了します。

Google Workspaceのアプリランチャーも利用できます。Google管理コンソールのカスタムSAMLアプリで「署名付きの応答」をオンにし、既存のACS URL、SPエンティティIDとプライマリメールのNameIDを使います。ランチャーからの応答は、固定したIdP証明書による応答全体の署名、Issuer、Audience、ACS、アサーションの有効期限と再利用を検証します。

署名検証後は案内画面を表示せず、HTTP 303でブラウザー照合へ移ります。同じGoogleアカウントに紐付く有効なvFileCenterセッションがあれば、ランチャーから共有エクスプローラーへ直接移動します。セッションがない場合や別のアカウントを選んだ場合は、同じブラウザーから通常のGoogle Workspace認証を自動で開始します。新しい認証要求との相関と、ランチャーで選んだアカウントとの一致を確認し、既存のアカウント紐付け、JIT許可ドメイン、二要素認証の設定を適用して共有エクスプローラーへ移動します。ランチャーの引き継ぎは同じブラウザーで2分間、一度だけ有効です。

GoogleのSAML認証へ引き継ぐ際は、署名検証済みのメールアドレスを `login_hint` としてGoogleに渡します。選択済みのアカウントに有効なGoogleセッションがあれば、Googleはアカウント選択を省略できます。[Google Workspaceのログインヒント](https://knowledge.workspace.google.com/admin/apps/sso-sign-in-flow-when-using-login-hints)

SP要求への署名や暗号化アサーション用のPFXが必要な場合は、各ノードの `Authentication.json` に `SamlSigningPfxPath` と `SamlSigningPfxPassword` を設定して再起動します。これらは管理画面・共有DBには保存しません。初期の一般認証設定はこのJSONからDBへ読み込み、その後のTOTPポリシーとSAML公開設定は管理画面から保存してノード間で共有します。初期化後にJSONを書き換えても、DB側の一般認証設定は上書きしません。

リバースプロキシでTLSを終端する場合は、アプリがHTTPSを認識できるようにWebサーバー設定の `ReverseProxyOverride_Enable` と `ReverseProxyOverride_TrustedSubnets` を設定し、信頼するプロキシのアドレス範囲を限定します。`X-Forwarded-Proto: https` が転送され、公開ホストとSAMLのベースURLが一致することを確認してください。アプリを直接HTTPSで公開する構成でも利用できます。

実Google Workspaceテナントとの疎通は、対象テナント・公開ホスト・証明書を設定した後の運用環境で確認します。自動テストでは検証用の署名付きSAML応答と、不正な署名・要求ID・Audience・Issuer・宛先・期限・再利用を検証しています。

## publish成果物の準備

Windowsのリポジトリルートで、セットアップ・検証後に作成します。

```powershell
.\scripts\dev.ps1 Setup
.\scripts\dev.ps1 Verify -Configuration Release
$env:DOTNET_CLI_HOME = Join-Path $PWD '.cli'
$env:NUGET_PACKAGES = Join-Path $PWD '.packages'
$dotnet = if (Test-Path '.dotnet/dotnet.exe') { '.dotnet/dotnet.exe' } else { 'dotnet' }
& $dotnet publish src/VehicleVision.Internal.vFileCenter -c Release --no-restore -p:PublishReadyToRun=false -o TestResults/publish
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
```

この例はReadyToRunを使わないframework-dependent配布です。実行先には対応する.NET 10のASP.NET Core Runtimeが必要です。[Microsoftの配布方式の説明](https://learn.microsoft.com/en-us/dotnet/core/deploying/)も参照してください。
`TestResults/publish/` のDLLだけでなく、`wwwroot`、依存DLL・runtimes、runtimeconfig/deps、ライセンスを含む全成果物を新しい配置先へコピーします。
Git管理のソースや `Frontend/node_modules` を運用先で展開する必要はありません。

起動前に、実行アカウント・公開範囲・割り当てたポート・保存先を設定します。開発用 `Debug` が作るHTTP 18081と、本番のポート設定を混同しないでください。
新規設定を用意せずに直接起動する場合の既定ポートはHTTP 80 / HTTPS 443です。最初はlocalhost限定等、確認用の公開範囲で起動します。

対話的な疎通確認は、配置先をカレントディレクトリにし、空の `approot` マーカーを置いて実行します。このマーカーで設定・データの基準を配置先に固定し、親のソースフォルダを基準として検出することを防ぎます。Enterで正常停止します。

```powershell
if (-not (Test-Path .\approot)) { New-Item -ItemType File -Path .\approot | Out-Null }
dotnet .\VehicleVision.Internal.vFileCenter.dll /notelnet Daemon Test
```

常時運用の起動・停止・再起動は、組織のサービス管理方法と実行アカウントを決めて構成します。この手順はサービス登録を自動実行しません。
本番導入、更新・切り戻し、復元時の確認は[運用手順](operations.md)に従って記録してください。


## バックアップと更新

DBにはユーザー・権限・階層・表示名・ゲストリンク・認証設定・Data Protectionキー等を保存し、実ファイルは別ディレクトリまたはBlobへ保存します。バックアップは両方が対応する時点で取得してください。SQLiteではアプリを停止して `Drive.db` と関連ファイルを含めて取得するか、SQLite対応のバックアップ方法を使用します。SQL ServerではDBのバックアップ機能を使用します。

`PrivateFiles` または共有ストレージ、従来の `Local/DataRoot` と設定、Blob方式のコンテナー内データ・メタデータ、PFXと復号に必要な情報も保管します。Data Protectionキーを失うと、保護されたゲストリンク情報等を復号できなくなります。Redisのログイン状態は再ログインで再作成できます。

publish出力には `LICENSE`、`NOTICE`、Coresのライセンス、フロント依存のライセンスを同梱します。`Local`・`Log`・開発用の `Frontend` は配布しません。更新時に運用データへpublish出力を混ぜたり、初期設定で既存設定を上書きしないようにします。

詳細な[開発・テスト・CI](development.md)も参照してください。

## 開発・CIの確認

`scripts/dev.ps1 Verify -Configuration Debug` と `-Configuration Release` でフロント品質チェックと全.NETテストを実行します。DB・Redis・Blob実接続テストをローカルで有効にする場合は、次の環境変数を指定してください。

```powershell
$env:FILECENTER_TEST_SQLSERVER_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
$env:FILECENTER_TEST_REDIS_CONFIGURATION = 'localhost:6379'
# AzuriteのBlobエンドポイントがlocalhost:10000で起動している場合
$env:FILECENTER_TEST_BLOB_CONNECTION_STRING = 'UseDevelopmentStorage=true'
.\scripts\dev.ps1 Verify
```

SQL Serverテストは `FileCenterTest_<GUID>` の専用DBを作成・削除します。Redisは固有のプレフィックスだけを使用し、全体削除は行いません。Blobはテストごとの専用コンテナーを作成・削除します。個別の環境変数がなければ対応する実接続テストをスキップします（SQL Server 1件、Redis 1件、Blob 7件）。

CIはWindowsのDebug・Releaseと実HTTP回帰に加え、Linuxの使い捨てSQL Server・Redis・Azuriteを使い、両DB・セッションストアとBlobを検証します。Blob保存で従来ゲスト・PIN・共有機能の実HTTP回帰、Windows Releaseでpublish成果物からのWebホスト回帰も実行します。DBのテスト用パスワードは実行ごとに生成し、マスクします。テスト結果のみを保存し、隔離環境の認証情報・アップロードファイルは成果物に含めません。
