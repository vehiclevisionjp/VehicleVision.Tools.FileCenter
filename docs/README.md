# vFileCenterドキュメント

利用者の操作と、管理・導入・開発の手順を分けて案内します。設定値や認証情報は実環境に合わせて用意してください。

| 資料 | 内容 |
| --- | --- |
| [改名・共通化の検証記録](validation-2026-11-10.md) | 自動検証、画面確認の未完了範囲、Azure実機受入の残事項。 |
| [共通基盤・改名の互換性](common-platform.md) | vCommonの共通要件、DesignReference、現状の適合差分、旧データ識別子の保持。 |
| [操作ガイド](user-guide.md) | 送受信、共有エクスプローラー、ZIP、共同管理、TOTP。 |
| [CSVインポート仕様](account-import.md) | 列名、空欄・更新・グループ追加の意味、GWSのCSV、プレビューと適用。 |
| [パスキー（既定無効）](passkeys.md) | 本人登録・名前変更・削除、必須TOTP、fresh再認証、追加DB schemaと未受入範囲。 |
| [拠点IP限定ID/PASS](local-password-access.md) | 許可CIDR、信頼するプロキシ、認証POST/TOTP/旧Cookieの拒否とSAMLの分離。 |
| [ローカルLinux QA](container-qa.md) | Dockerを使う隔離ビルド/HTTP/画面確認。本番配備先はAzure PaaS。 |
| [構成と運用](deployment.md) | 初期管理者、設定パス、SQLite / SQL Server、Inproc / Redis、SAML/GWS、publish。 |
| [Azure App ServiceとBlob Storage](azure-storage.md) | Webホスト、永続領域、Blob設定・RBAC、証明書、バックアップ。 |
| [運用手順](operations.md) | 本番導入チェックリスト、更新・復元、障害切り分け、受入確認。 |
| [開発・テスト・CI](development.md) | コマンド、フロント開発、テスト条件、CI、依存更新、ドキュメント更新。 |
| [アプリケーション構成](architecture.md) | コンポーネント、認証・権限、保存データ、現在の実装範囲。 |
| [Coresの整理内容](cores.md) | 上流の取り込み元、残した機能、.NET 10への変更。 |
| [著作権とライセンス](licensing.md) | 原著作権の保持、PMC表記、配布時のライセンス同梱。 |

## 読む順番

- 初めて使う方は、操作ガイドのログイン・共有エクスプローラーの章から確認します。
- 導入担当者は、構成と運用で構成を決め、運用手順の本番導入チェックリストに記録します。
- アカウント管理者は、操作ガイドのユーザー管理とCSVインポート仕様を確認します。
- 開発者は、リポジトリの[README](../README.md)、開発・テスト・CI、アプリケーション構成の順に確認します。

## 検証済みの範囲

2026-10-29時点の検証では、WindowsのDebug / Release、フロント品質チェック、実HTTP回帰、SQL Server・Redis・Azurite実接続、Blob保存の実HTTP、Webホスト、publish時の資産・ライセンス同梱を確認しています。
Azure実環境・実Google Workspaceテナントとの接続と本番展開は、公開URL・証明書・運用アカウントを設定してから確認します。
自動テストの成功を、本番環境の設定・受入確認済みという意味では扱いません。

`upstream/` の資料は取り込み元の歴史資料です。現行手順はこの一覧の資料を参照してください。

