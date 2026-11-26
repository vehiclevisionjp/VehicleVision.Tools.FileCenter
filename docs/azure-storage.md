<!-- vFileCenterの本番配備先はAzure PaaS（App Service前提）。Dockerは必須ではない。 -->
# Azure App ServiceとBlob Storage

vFileCenter は東日本の vHub と同じ Azure リソースグループ、Windows App Service Plan、Azure SQL Elastic Pool に配置します。専用 Web App と DB の名前はどちらも vehiclevision-vfilecenter です。共有エクスプローラーとゲスト送受信のファイルは、vFileCenter 専用の Azure Storage アカウントに保存します。共有基盤の構成と収容確認は [vInfra の Azure 台帳](https://github.com/vehiclevisionjp/VehicleVision.Internal.vInfra/blob/main/docs/azure-applications.md) を参照してください。

GWS SAMLと拠点IP限定ID/PASSは[共通基盤](common-platform.md)と[接続元制限](local-password-access.md)に従う。App Serviceの実入口で、信頼proxy・転送段数・HTTPS・解決後の接続元を確認する。`ASPNETCORE_FORWARDEDHEADERS_ENABLED`だけで任意の転送元を信用させない。

既存`HOME/data/FileCenter`、旧RuntimeApplicationId、Blobのcontainer/prefix、DB/Redis、Data Protection証明書・鍵、GWSのSP/ACS設定を照合してから切り替える。Key Vault参照を採用する場合も、既存のアプリ設定名と権限を維持し、PFX/パスワード/接続文字列をGitへ置かない。

[ドキュメント一覧](README.md) / [共通設定](deployment.md) / [バックアップ・障害対応](operations.md)

Windows x64、導入済みの.NET 10を使うframework-dependent構成を対象とします。この資料は設定手順であり、Azureへの配置や実環境の受入確認が完了した記録ではありません。

## 本番の配置と命名

| 項目 | 本番設定 |
| --- | --- |
| Azure リソースグループ・リージョン | VehicleVision ／ 東日本 |
| Windows App Service Plan | vehiclevision-pl-private（vHub と共有） |
| Azure SQL 論理サーバー・Elastic Pool | vehiclevision-pl-private（vHub と共有） |
| Azure Blob | vFileCenter 専用ストレージアカウントの非公開 filecenter コンテナー |
| App Service Web App 名 | **vehiclevision-vfilecenter** |
| App Service カスタムドメイン | **vhub-fs.vehiclevision.jp** |
| 公開 Origin・SAML の SamlPublicBaseUrl | https://vhub-fs.vehiclevision.jp |
| Google Workspace の SP Entity ID・SamlEntityId | https://vhub-fs.vehiclevision.jp/Saml |
| Google Workspace の ACS URL | https://vhub-fs.vehiclevision.jp/Saml/Acs |
| Google Workspace の開始 URL | https://vhub-fs.vehiclevision.jp/Saml/Login |
| パスキー Origin・RP ID | https://vhub-fs.vehiclevision.jp ／ vhub-fs.vehiclevision.jp |
| Azure SQL 専用DB名 | **vehiclevision-vfilecenter** |

この表は新規本番構成の設定値です。App Service のカスタムドメイン、TLS、DNS、Google Workspace の SAML アプリは配備時に設定します。既存環境を引き継ぐ場合は切替前に DB と SAML 登録を照合してください。パスキーは登録先の RP ID に結び付くため、本番カスタムドメインでの受入後に登録します。

## 起動方式とデータの場所

App Serviceでは `WEBSITE_SITE_NAME` を検出してWebホストで起動します。従来の `Daemon Test` や標準入力による停止は使いません。IISとの連携でポート・プロセスの起動停止を扱うため、この方式では `WebServer.json` の80/443待受設定を使いません。単体で同じホストを確認する場合は `dotnet VehicleVision.Internal.vFileCenter.dll --web --urls http://localhost:18183` を使用できます。

設定・ログの基準は、`FILECENTER_DATA_ROOT` に指定した絶対パスです。App Serviceで省略すると、環境変数 `HOME` 配下の `data/FileCenter` を使います。ドライブ文字を固定せず、実環境の `HOME` を確認してください。[Microsoftのファイルシステム仕様](https://learn.microsoft.com/en-us/azure/app-service/operating-system-functionality)ではHOMEを永続共有領域、ローカル一時領域を非永続としています。

以下の `<data-root>` はこの解決済みパスを表します。

| 対象 | 保存先 |
| --- | --- |
| 初期管理者・認証・DB/ストレージ設定 | `<data-root>/Local/App_VehicleVision.Internal.FileCenter/Config/Identity/` |
| PIN・アップロード上限・SMTP | `<data-root>/Local/App_VehicleVision.Internal.FileCenter/Config/FileCenter/Settings.json` |
| SQLiteを選んだ場合のDB | `<data-root>/Local/App_VehicleVision.Internal.FileCenter/Drive.db` |
| ログ | `<data-root>/Log/` |
| 共有エクスプローラーの一時ZIP | `<data-root>/Local/App_VehicleVision.Internal.FileCenter/PrivateTemp/` |
| Local方式の共有ファイル | `FILECENTER_FILE_STORAGE_PATH`、省略時は `<data-root>/Local/App_VehicleVision.Internal.FileCenter/PrivateFiles/` |
| Local方式の従来ゲスト領域 | `FILECENTER_LEGACY_STORAGE_PATH`、省略時は `<data-root>/LegacyFiles/` |
| Blob方式の実ファイル | 次章のコンテナー内。`FileStoragePath` は使いません。 |
| Blob方式の従来機能の書き込みキャッシュ | OS一時領域の `VehicleVision.FileCenter/LegacyWrites/`。永続データではありません。 |

`FILECENTER_LEGACY_STORAGE_PATH` は絶対パス指定です。これとデータルートの指定がない従来起動だけが `Settings.json` の `DataStoreRootDir` を使用します。Blob方式ではこのローカルパスは従来機能の仮想的な基準となり、データはBlobへ保存します。

Blobを使っても設定、ログ、ZIP、従来機能の書き込みキャッシュにはディスクを使います。配置先の `wwwroot` とデータを分け、ディスク容量・同時処理数を監視してください。実ファイルの読取不能時にLocalへ自動フォールバックはしません。

## Blobの構成と権限

1. 東日本の VehicleVision リソースグループに vFileCenter 専用の Azure Storage アカウントを用意し、非公開コンテナー filecenter を作成します。ブラウザーへの匿名公開は不要です。アプリは初期化時にコンテナーの作成を試み、既存コンテナーは属性を検査します。匿名アクセスが有効なら起動を拒否します。
2. App ServiceのマネージドIDを有効にし、対象コンテナーのスコープで **Storage Blob Data Contributor** を割り当てます。コンテナー自体をアプリに新規作成させる場合は、作成可能な親スコープの権限も必要です。運用では管理者が事前作成する構成にします。Azureの管理プレーンのContributorだけではBlobデータ権限を代替しません。[BlobデータのRBAC仕様](https://learn.microsoft.com/en-us/azure/storage/blobs/assign-azure-role-data-access)を参照してください。
3. アプリからBlobのHTTPSエンドポイントへの到達を許可します。Private Endpointを使う場合はネットワーク経路とDNSも確認します。
4. 下記の設定を指定して再起動します。認証はAzure SDKの `DefaultAzureCredential` を利用します。システム割り当てIDならクライアントIDは空欄、ユーザー割り当てIDなら対象IDのクライアントIDを指定します。

```json
{
  "FileStorageProvider": "AzureBlob",
  "BlobServiceUri": "https://your-storage-account.blob.core.windows.net/",
  "BlobContainerName": "filecenter",
  "BlobPrefix": "production",
  "BlobManagedIdentityClientId": ""
}
```

これは `Infrastructure.json` のストレージ部分の例です。DB・セッション・証明書設定と同じJSONに統合するか、App Serviceのアプリ設定で環境変数を指定します。接続文字列・パスワード・秘密鍵をソースへ保存しないでください。

| 環境変数 | 内容・既定値 |
| --- | --- |
| `FILECENTER_FILE_STORAGE_PROVIDER` | `Local`（既定）または `AzureBlob`。従来ゲストと共有ファイルの両方に適用。 |
| `FILECENTER_BLOB_SERVICE_URI` | HTTPSのBlobサービスURL。コンテナー・SAS・資格情報を含めない。 |
| `FILECENTER_BLOB_CONTAINER_NAME` | コンテナー名。既定は `filecenter`。 |
| `FILECENTER_BLOB_PREFIX` | アプリ用の接頭辞。既定は空文字。`..`、`.` のパス要素とバックスラッシュは不可。 |
| `FILECENTER_BLOB_MANAGED_IDENTITY_CLIENT_ID` | ユーザー割り当てマネージドIDを選ぶ場合のクライアントID。 |
| `FILECENTER_BLOB_CONNECTION_STRING` | 開発・互換用途。非空ならサービスURL・マネージドID認証より優先する。 |

環境変数がJSONより優先します。マネージドID方式へ変更するときは、古い接続文字列の環境変数とJSON値を取り除きます。例の `production` は任意値です。異なる環境が同じ保存先を更新しないよう、コンテナーとDBを分離してください。接頭辞は名前の区分であり、Azure RBACの権限境界ではありません。

| Blobキー | 保存するもの |
| --- | --- |
| `<prefix>/objects/<GUIDのN形式>` | 共有エクスプローラーと新しいゲスト受付の実ファイル。階層・表示名・共有権限はDB。 |
| `<prefix>/legacy/<従来の相対パス>` | 従来の送受信、認証情報ファイル、アクセスログ等。ディレクトリを表すBlobも含む。 |

接頭辞が空の場合は先頭の `<prefix>/` を省きます。従来ディレクトリのマーカーは `filecenter_directory=true` のメタデータを持ちます。バックアップではBlob本体だけでなく、このメタデータも保持してください。ポータル等からファイル名やマーカーを直接編集する運用は避けます。

**保存方式の切替で既存ファイルは移行しません。** DBを保持したままLocalから空のBlobへ切り替えると、一覧に項目があっても本体を取得できなくなります。Blobのコンテナー名・接頭辞を変えた場合も同じです。自動移行・自動取り込み機能はありません。

## App Serviceの設定順序

1. vHub と同じ Windows App Service Plan に専用 Web App vehiclevision-vfilecenter を用意します。64bit を選び、Kuduで `dotnet --list-runtimes` を実行し、.NET 10のASP.NET Core Runtimeが利用できることを確認します。[App Serviceの.NET構成](https://learn.microsoft.com/en-us/azure/app-service/configure-language-dotnetcore)を参照してください。
2. 前章のBlob、SQL Server/Azure SQL、必要ならRedisへの到達・認証を設定します。vHub と同じ Azure SQL Elastic Pool に専用 DB vehiclevision-vfilecenter を用意し、初回のテーブル作成権限を与えます。アプリの接続文字列は `FILECENTER_DATABASE_CONNECTION_STRING` に設定し、Azureポータルの接続文字列欄から自動取得する前提にはしません。
3. 下表のアプリ設定とData Protection証明書を用意します。HTTPS Onlyを有効にし、公開URLとSAMLの設定を一致させます。
4. publish成果物全体（`web.config`、配信資産、依存DLL、ライセンスを含む）を配置し、アプリ基準を固定する `approot` マーカーを置きます。Run From Package等で配置先が読み取り専用でも、データは前述の外部領域へ書きます。ポートを80/443へ固定する追加設定はしません。
5. 最初は1インスタンスで起動し、`/healthz` の200と `{"status":"ready"}`、管理者ログイン、ファイルの送受信を確認します。ヘルスチェックのパスは `/healthz` です。この応答は起動完了を示し、リクエストごとにDB・Redis・Blobの疎通を再検査するものではありません。
6. 管理者のパスワード・TOTP、ユーザー、共有、PIN、SAMLを設定し、[運用手順の受入確認](operations.md)を実施します。スケールアウトする場合はノード切替も確認します。

| アプリ設定 | 指定例・意味 |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production`。 |
| `FILECENTER_DATA_ROOT` | 省略で `HOME/data/FileCenter`。上書き時は永続領域の絶対パス。`%HOME%` という文字列の自動展開はしない。 |
| `FILECENTER_DATABASE_PROVIDER` | `SqlServer`。SQLiteはローカル・単一プロセス検証向け。 |
| `FILECENTER_DATABASE_CONNECTION_STRING` | Azure SQL の接続文字列。Database=vehiclevision-vfilecenter を指定し、TLS を検証したうえで接続認証と DB 権限を構成。 |
| `FILECENTER_SESSION_PROVIDER` | 単一プロセスでは `Inproc`、ノードをまたぐ認証チケット共有には `Redis`。 |
| `FILECENTER_REDIS_CONFIGURATION` | Redis利用時のTLS・認証込み接続設定。実値は保護して管理。 |
| `FILECENTER_REDIS_INSTANCE_NAME` | 環境固有のプレフィックス。共有するノード間では同じ値。 |
| `FILECENTER_FILE_STORAGE_PROVIDER` | `AzureBlob`。その他のBlob項目は前章。 |
| `WEBSITE_LOAD_CERTIFICATES` | 次章のData Protection証明書の拇印。 |
| `FILECENTER_DATA_PROTECTION_CERTIFICATE_THUMBPRINT` | 同じ証明書の40桁の16進数拇印。 |

### Data Protection証明書

App Serviceではワーカーの入れ替えに備え、**Data Protection用の証明書を必須**にしています。省略すると起動に失敗します。HTTPSバインド用証明書が自動的にこの用途へ設定されるわけではありません。

秘密鍵付きのPFXをApp Serviceへ追加し、`WEBSITE_LOAD_CERTIFICATES` と `FILECENTER_DATA_PROTECTION_CERTIFICATE_THUMBPRINT` にその拇印を指定します。Windows では `CurrentUser/My` の証明書ストアを優先します。設定した拇印に一致し、有効期間内で RSA 秘密鍵を持つ証明書を使います。この用途には自己署名証明書も使えます。[Microsoftのアプリコード向け証明書手順](https://learn.microsoft.com/en-us/azure/app-service/configure-ssl-certificate-in-code)を参照してください。証明書をアプリへ読み込む方式はApp Serviceプランの対応条件も確認します。

代わりに `FILECENTER_DATA_PROTECTION_CERTIFICATE_PATH` と `FILECENTER_DATA_PROTECTION_CERTIFICATE_PASSWORD` でPFXファイルを指定することもできます。ファイル方式と拇印方式は同時に指定できません。秘密鍵は配置用ZIPや `wwwroot` に含めず、実行アカウントに限定した場所で保管します。Data Protectionのキーリング自体はDBへ保存します。

復元先・全ノードで同じキーを復号できるよう証明書と秘密鍵を保管します。証明書設定の変更だけでは既存キーを再暗号化しません。旧キーの復号に必要な証明書を失わず、更新前に復元を検証してください。SAMLのSP署名用PFXは別設定です。

### 複数インスタンスと制約

全ノードで同じDB・Redis設定・Blobコンテナーと接頭辞・Data Protection証明書を使います。設定ファイルの永続領域、PIN・従来領域・SAML署名用PFX等の参照先もそろえます。Inprocはプロセス内だけなので、再起動・プロセス切替では再ログインが必要です。

Blobの単体上書きにはETag条件を使い、古い書き込みが新しいデータを黙って上書きすることを防ぎます。ただし従来ゲスト領域の複数ファイル操作・ディレクトリ移動はコピーと削除を組み合わせるため、全体は原子的ではありません。従来領域への同時更新を含む運用は、実環境で競合・再試行を確認します。複数ノードの受入確認は未実施です。

アプリの上限とは別にIIS・プロキシのリクエストサイズとタイムアウトが適用されます。大容量のアップロード・ZIPは、実際の経路と容量で確認し、アプリの上限だけを根拠に利用可能サイズを決めないでください。

## バックアップと復元

DB、設定、Blobの `objects/` と `legacy/`、Data Protection証明書・秘密鍵を一組として保管します。Blobのメタデータも保存対象です。アプリを停止して書き込みを止め、DBとBlobの復元時点をそろえます。復元は別コンテナーと隔離DBで先に検証してください。

Azureの論理削除・バージョン管理・バックアップは運用側で構成します。[Blob論理削除の仕様](https://learn.microsoft.com/en-us/azure/storage/blobs/soft-delete-blob-overview)を参照し、保管期間と復旧方法を決めてください。アプリのゴミ箱で完全削除すると、アプリのデータと対象 Blob が削除されます。Azure が保管する削除済み世代やバックアップには Azure 側の保存設定が適用されます。Blobの世代だけを戻しても、DB・権限・設定は復元されません。

ZIP・書き込みキャッシュとRedisのログイン状態は永続ファイルのバックアップ対象ではありません。Redisを復元しない場合は再ログインします。既存データの復元手順と障害別の確認事項は[運用手順](operations.md)を参照してください。
