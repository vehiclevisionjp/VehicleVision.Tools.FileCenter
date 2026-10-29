# 構成と運用

## 初回起動と設定ファイル

アプリ識別子は `VehicleVision.Internal.FileCenter` です。以下の相対パスは、起動時のアプリ本体フォルダを基準にします。旧識別子・旧領域からの自動移行処理はありません。

| パス | 内容 |
| --- | --- |
| `Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json` | HTTP/HTTPSポート、公開範囲等のWebサーバー設定。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/FileCenter/Settings.json` | 既存ゲスト機能、PIN、アップロード上限、SMTP等。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/InitialAdministrator.json` | ユーザーが存在しない初回起動時に生成する管理者情報。 |
| `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/Infrastructure.json` | DB・セッション・共有ストレージ・Data Protection証明書。起動時に読みます。 |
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
  "DatabaseConnectionString": "Server=sql.example.internal;Database=FileCenter;Integrated Security=true;Encrypt=true;TrustServerCertificate=false",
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
| `FILECENTER_FILE_STORAGE_PATH` | `FileStoragePath` |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_PATH` | `DataProtectionCertificatePath` |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_PASSWORD` | `DataProtectionCertificatePassword` |

認証チケットもサーバー側ストアに保存します。Inprocではプロセス再起動でセッションが失われ、再ログインが必要です。Redisではチケットを共有し、ログアウトによる削除もノード間で反映します。

複数ノードでは、同一DB・Redis・プレフィックス・実ファイルの保存先を共有してください。各ノードの `FileStoragePath` は同じ実体の共有ストレージを指す必要があります。従来ゲスト機能も複数ノードで提供する場合は、その `Local/DataRoot` 等の既存データ・設定も共有構成にする必要があります。Redisを設定するだけではファイルや既存ゲスト設定は共有されません。

Data ProtectionのキーリングはDBに保存します。Windowsの単一ノード・Inprocでは標準でDPAPIを利用します。Redisや複数ノードでは共通のPFXとパスワードを各ノードに設定し、同じ証明書でキーを復号できるようにしてください。Redis利用時に証明書を省略するとキーリングはDB内で暗号化されません。秘密鍵は公開用の `wwwroot` に置かず、実行アカウントだけが読める場所に保管します。

## SAMLとGoogle Workspace

Google WorkspaceにはカスタムSAMLアプリとして接続します。OIDCやDirectory APIによるユーザー同期は実装していません。ユーザーは管理者が作成するかCSVで事前登録します。

設定項目とGoogle側の登録方法は [Google Workspace公式手順](https://knowledge.workspace.google.com/admin/apps/set-up-your-own-custom-saml-app) も参照してください。

1. FileCenterをHTTPSで公開します。開発用HTTPのままではSAMLログインできません。
2. Google管理コンソールでカスタムSAMLアプリを作成し、GoogleのSSO URL・Entity ID・署名用公開証明書を取得します。
3. FileCenterの「認証設定」に、SP Entity ID、公開ベースURL、GoogleのIdP Issuer / Entity ID、SSO URL、署名証明書PEMを設定します。
4. Google側のACS URLを `https://公開ホスト/Saml/Acs`、Entity IDをFileCenterのSP Entity IDと一致させます。NameIDには対象ユーザーのプライマリメール等、安定した一意値を使います。
5. FileCenterのユーザー管理またはCSVの `samlSubject` に、Googleが送るNameIDを完全一致で登録します。メールアドレスが同じでも自動で既存アカウントに紐付けません。
6. Google側で対象ユーザーにアプリの利用を許可します。FileCenterのログイン画面から開始し、通常ユーザー・未登録ユーザー・TOTP必須ユーザーについて確認します。

SAML応答の署名、Issuer、Audience、ACS、要求ID、有効期限、ブラウザーとの対応、再利用を検証します。IdP証明書は管理者が設定した公開鍵に固定します。更新時は新しい証明書と有効期間を確認して設定を更新してください。IdP属性からの管理者権限・グループ自動付与は行いません。

メタデータは `/Saml/Metadata` です。SP起点のログインを利用します。IdP起点の未要求応答は受け付けず、ログアウトはFileCenterのセッションのみを終了します。IdP全体のシングルログアウトは実装していません。

SP要求への署名や暗号化アサーション用のPFXが必要な場合は、各ノードの `Authentication.json` に `SamlSigningPfxPath` と `SamlSigningPfxPassword` を設定して再起動します。これらは管理画面・共有DBには保存しません。初期の一般認証設定はこのJSONからDBへ読み込み、その後のTOTPポリシーとSAML公開設定は管理画面から保存してノード間で共有します。初期化後にJSONを書き換えても、DB側の一般認証設定は上書きしません。

リバースプロキシでTLSを終端する場合は、アプリがHTTPSを認識できるようにWebサーバー設定の `ReverseProxyOverride_Enable` と `ReverseProxyOverride_TrustedSubnets` を設定し、信頼するプロキシのアドレス範囲を限定します。`X-Forwarded-Proto: https` が転送され、公開ホストとSAMLのベースURLが一致することを確認してください。アプリを直接HTTPSで公開する構成でも利用できます。

実Google Workspaceテナントとの疎通は、対象テナント・公開ホスト・証明書を設定した後の運用環境で確認します。自動テストでは検証用の署名付きSAML応答と、不正な署名・要求ID・Audience・Issuer・宛先・期限・再利用を検証しています。

## バックアップと更新

DBにはユーザー・権限・階層・表示名・ゲストリンク・認証設定・Data Protectionキー等を保存し、実ファイルは別ディレクトリへ保存します。バックアップは両方が対応する時点で取得してください。SQLiteではアプリを停止して `Drive.db` と関連ファイルを含めて取得するか、SQLite対応のバックアップ方法を使用します。SQL ServerではDBのバックアップ機能を使用します。

`PrivateFiles` または共有ストレージ、従来の `Local/DataRoot` と設定、PFXと復号に必要な情報も保管します。Data Protectionキーを失うと、保護されたゲストリンク情報等を復号できなくなります。Redisのログイン状態は再ログインで再作成できます。

publish出力には `LICENSE`、`NOTICE`、Coresのライセンス、フロント依存のライセンスを同梱します。`Local`・`Log`・開発用の `Frontend` は配布しません。更新時に運用データへpublish出力を混ぜたり、初期設定で既存設定を上書きしないようにします。

## 開発・CIの確認

`scripts/dev.ps1 Verify -Configuration Debug` と `-Configuration Release` でフロント品質チェックと全.NETテストを実行します。DB・Redis実接続テストをローカルで有効にする場合は、次の環境変数を指定してください。

```powershell
$env:FILECENTER_TEST_SQLSERVER_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
$env:FILECENTER_TEST_REDIS_CONFIGURATION = 'localhost:6379'
.\scripts\dev.ps1 Verify
```

SQL Serverテストは `FileCenterTest_<GUID>` の専用DBを作成・削除します。Redisは固有のプレフィックスだけを使用し、全体削除は行いません。環境変数がなければ実接続の2テストはスキップします。

CIはWindowsのDebug・Releaseと実HTTP回帰に加え、Linuxの使い捨てSQL Server・Redisを使い、両プロバイダー・ストアのテストを実行します。DBのテスト用パスワードは実行ごとに生成し、マスクします。テスト結果のみを保存し、隔離環境の認証情報・アップロードファイルは成果物に含めません。
