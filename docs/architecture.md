# アプリケーション構成

[ドキュメント一覧](README.md) / [構成と運用](deployment.md)

## 構成と入口

```mermaid
flowchart LR
    Browser[ブラウザー: UIkit / TypeScript / SCSS] --> MVC[Razor / MVC]
    MVC --> Legacy[従来ゲスト・PIN]
    MVC --> Drive[共有エクスプローラー]
    MVC --> Account[ID/PASS / SAML / TOTP・管理]
    Drive --> Access[ユーザー・グループ権限]
    Account --> DB[(SQLite または SQL Server)]
    Access --> DB
    Drive --> Files[Local / Blob objects]
    Legacy --> LegacyFiles[Local / Blob legacy]
    Account --> Sessions[Inproc または Redis]
```

| 入口 | 主な役割 |
| --- | --- |
| `/healthz` | 起動完了を返す匿名ヘルスチェック。依存サービスの毎回の疎通検査は行わない。 |
| `/`、`/u/`、`/delete/` | 従来の送信、ゲスト領域作成、URLの緊急削除。 |
| `/Explorer` | 認証ユーザーのサイト一覧。 |
| `/Explorer/Site/{id}` | サイト内の一覧、階層、検索、選択操作。 |
| `/Explorer/Sharing/{id}` | 共有先、サイト設定、ゲスト受付の管理。 |
| `/Guest/{id}/{token}` | サイトのゲストアップロード専用受付。 |
| `/Account/Login`、`/Account/Verify` | ID/PASSとTOTP・復旧コードによるログイン。 |
| `/Saml/Login`、`/Saml/Acs` | SP起点のSAMLログインと応答受信。 |
| `/Administration`、`/AccountImport`、`/AppSettings` | 管理者専用のアカウント・CSV・システム設定。 |

変更操作はPOSTで行い、新しい共有・管理フォームではCSRF検証を適用します。SAMLのACSはプロトコル上の例外として、署名と要求・ブラウザーとの対応等で検証します。
これらはアプリ内の入口の説明です。汎用の外部連携用REST API仕様ではありません。

## 権限の単位

サイトが共有・権限継承の単位です。サイト内の個別フォルダに別のACLを設定する機能はありません。

- 所有者とシステム管理者は共同管理権限を持ちます。
- 直接のユーザー指定と所属グループ指定を評価し、最も強い権限を採用します。
- 閲覧は一覧・ダウンロード、編集はアップロード・フォルダ操作・ゴミ箱・復元、共同管理は共有・サイト設定も扱います。
- フォルダ作成は編集権限に加え、サイトの作成許可にも従います。既存フォルダの移動は禁止しません。
- 共有解除・所属変更はDBから確認します。ユーザー無効化・ロック・セキュリティスタンプ変更もセッション利用時に確認します。

ダウンロードや移動は、対象サイトと、削除済み祖先がないことを確認します。GUIDやファイルURLを知っているだけでは、認証ユーザー用ファイルへアクセスできません。
PINは従来機能の簡易アクセス用です。PINの入力だけでは共有エクスプローラーへログインしません。

## DBと実ファイル

[DriveDbContext](https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/blob/master/src/VehicleVision.Internal.vFileCenter/Data/DriveDbContext.cs)がIdentityと共有メタデータを管理します。

| モデル・保存先 | 内容 |
| --- | --- |
| Identityテーブル | ユーザー、管理者ロール、パスワードハッシュ、TOTP、SAML連携。 |
| `Sites` | 所有者、表示名、フォルダ作成可否、ゲスト受付情報、従来ゲスト領域との対応。 |
| `Nodes` | GUID、サイト、親ID、表示名、フォルダ種別、サイズ、削除状態。 |
| `Groups` / `GroupMembers` / `Grants` | グループ、所属、ユーザー・グループ宛の権限。 |
| `Configuration` | 共有する認証ポリシーとSAML公開設定。 |
| `DataProtectionKeys` | 保護データのキーリング。PFXでの暗号化設定はノード側。 |
| `ImportJobs` | 作成管理者に紐付く、保護されたCSV適用計画と期限。 |
| `SamlRequests` / `SamlReplays` | SAMLの要求対応と再利用防止。 |
| `PrivateFiles` / `FileStoragePath` / Blobの `objects/` | GUID名の実ファイル。表示名はDBに保存。 |

実ファイルは `IDriveObjectStore` でLocal/Blobを切り替えます。Blobの従来機能は `AzureBlobFileSystem` が `legacy/` 以下のファイル・ディレクトリメタデータへ対応付けます。書き込みキャッシュとZIPには一時ファイルを使います。保存先の自動移行はありません。詳細は [AzureとBlobの構成](azure-storage.md) を参照してください。

同じ親の下でも表示名を一意制約にしません。ZIP化では重複名に連番を付け、親と子の重複選択をまとめ、空フォルダも収録します。
ゴミ箱への移動は論理削除です。共同管理権限で選択項目またはサイト全体のゴミ箱を完全削除できます。保存期間を過ぎた項目は定期処理で削除します。DB からの削除と実ファイルの削除キューを同じトランザクションで記録し、ストレージへの削除が失敗した場合は再試行します。

## 認証と共有ストア

認証はASP.NET Core Identityを利用し、認証チケットをInprocまたはRedisに保存します。認証CookieのHttpOnlyを有効にし、有効期間は8時間です。
Data ProtectionのキーリングをDBに保存するため、復元時にはDB・暗号化証明書・実ファイルの対応を維持します。

SAMLアカウントはIdP IssuerとNameIDに対応付けます。メール一致による自動紐付けや、IdP属性からの管理者・グループ自動付与は行いません。
TOTPは全体・個別の必須設定を持ち、SAMLログインにも適用します。復旧コードは1回限り使用できます。

期限切れのCSV適用計画・SAML要求・再利用記録はバックグラウンドで定期的に整理します。利用時にも期限を検証するため、削除待ちの記録が期限を延長することはありません。

## 現在の実装範囲

| 項目 | 動作・制約 |
| --- | --- |
| 従来ゲスト領域 | ログインして新規作成した領域を共有サイトとして管理します。従来の実ファイルは従来のダウンロード画面で開きます。認証ユーザー用一覧への自動移し替えはありません。 |
| フォルダ操作 | 移動は同じサイト内、検索は現在のフォルダ内です。 |
| SAML | SP起点のログインを利用し、ログアウトはFileCenterのセッションのみを終了します。 |
| アカウント供給 | 管理者による作成とCSV取込です。OIDC・GWS Directory APIによる同期はありません。 |
| DB | 初回はEnsureCreatedで作成します。既存スキーマ更新、SQLiteとSQL Serverの間の自動移行はありません。 |
| Blob | 非公開コンテナーを要求。従来ディレクトリ移動はコピー・削除の組み合わせで、全体は原子的ではない。Azure実環境の受入確認は未実施。 |
| 複数ノード | DB・Redisだけでなく実ファイル・必要な従来データ・証明書を共有します。実ノード切替は導入先で受入確認します。 |

コードとテストの対応は[開発・テスト・CI](development.md)、運用上の確認は[運用手順](operations.md)を参照してください。
