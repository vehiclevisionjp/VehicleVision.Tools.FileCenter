# vFileCenterと共通基盤

vFileCenterは、リポジトリ名のパターンだけで除外せず、Internal社内アプリとして[vCommon](https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon)の共通基準の対象とする。

## 正本

| 対象 | 正本 |
| --- | --- |
| 共通要件、GWS SAMLと拠点IP限定のID/PASS、配備・WAF運用 | [vCommon共通要件](https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon/blob/main/docs/requirements.md) |
| デザイン、書体、トークン、アイコン、共通部品 | [DesignReference](https://github.com/vehiclevisionjp/VehicleVision.DesignReference) |
| 共通デザインの固定版適用・検査 | [vCommonデザイン契約](https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon/blob/main/docs/design.md) |
| ファイル共有、PIN、ユーザー・グループ、データ保存、アプリ固有設定 | このリポジトリの[ドキュメント一覧](README.md) |

デザインに不足する規定や部品はDesignReferenceへ書き戻し、その固定版を取り込む。vFileCenter内に別のデザイン規定を育てない。UIkit 3の既存UIを維持し、共通トークン・書体・Google Icons・製品アイコンの適用を追跡する。

## 改名と既存設定の互換性

GitHubリポジトリ名は `VehicleVision.Tools.FileCenter`、製品名は `vFileCenter`。ソリューション、アプリのプロジェクト、名前空間には `VehicleVision.Internal.vFileCenter` を引き続き使用する。

永続データを参照する実行時識別子は`FileCenterConsts.RuntimeApplicationId = "VehicleVision.Internal.FileCenter"`で固定する。`AppName`・単一起動キー・Data Protectionのアプリ名にはこの旧識別子を継続使用する。

- `Local/App_VehicleVision.Internal.FileCenter/`以下の設定・DB・既存領域を継続使用する。
- Cookie名`VehicleVision.FileCenter`、セッションCookie名`VehicleVision.FileCenter.Session`、Redisの既定prefixを維持する。
- `FILECENTER_*`環境変数、Azureの既定`HOME/data/FileCenter`、Blob・証明書・SAML SP設定を維持する。
- リポジトリ名の変更に伴う実行DLL名、publish元パス、起動コマンドの変更は不要。
- カスタムの既存サイトタイトルは保存値を優先し、改名だけで書き換えない。

この変更は旧DBや旧領域から新領域への自動移行ではない。改名前と同じデータルートを明示し、バックアップと[運用確認](operations.md)を行う。名前空間変更は外部からこのアプリの型を参照している独自コードに影響するため、新しいアセンブリで再ビルドする。

## 共通要件への現在の適用状況

2026-11-10のソース確認。各項目は実装・静的/ローカル検証と本番確認を区別する。

| 要件 | 現在の状態 |
| --- | --- |
| AzureはPaaS前提、Docker必須の対象外 | App Service用Webホスト、Blob、永続領域、証明書の構成手順がある。Azure実機の受入確認は別途必要。 |
| 本番配備先 | vHub と同じ Azure App Service Plan・SQL Elastic Pool に専用 Web App・DB を配置する方針。ファイルは専用ストレージアカウントの Azure Blob に保存する。[本番の配置](azure-storage.md) の構成で受入を行う。 |
| GWS SAML | SAML SP・署名検証・GWS設定手順と合成応答テストがある。実テナントの設定・対話式試験は導入環境ごとに確認する。 |
| ID/PASSは承認済み拠点IPのみ | vCommon固定版ガードを導入。[拠点IP制限](local-password-access.md)で認証POST・TOTP継続・旧Cookie・限定プロキシを検証。実公開入口の確認は導入時に実施。 |
| DesignReferenceに従う | UIkit 3.25.29、DesignReference固定版の共通トークン・Zen系/Myrica・Google Icons・vF製品アイコンをローカル配信。明示型テーマと出典検査を実装。鉄紺ヘッダー・製品識別・テーマ上部導線と共通状態クラスを適用。最終実画面の受入は別途記録。 |
| WAF導入・運用 | 共通導入・例外・ログ・更新・切り戻し規約を使用する。FileCenterの大容量アップロード・ZIP・PIN/ゲスト経路は固有の検証対象として記録する。 |

本改名に新しい本番配備は含まれない。未完了事項を残したまま「共通基準適合済み」と表示せず、利用側の移行と検証を個別の変更で追跡する。
