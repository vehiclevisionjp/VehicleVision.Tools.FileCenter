# VehicleVision.Tools.FileCenter

IPA-DN-FileCenterを元にした、組織のサーバーに導入できるファイル共有システムです。
ゲスト向けの送受信とPINアクセスを残し、認証ユーザー向けの共有エクスプローラーを提供します。

## 主な機能

- サイトをユーザー・グループ単位で共有し、閲覧・編集・共同管理の権限を設定。
- 階層フォルダ、同一名の項目、複数選択、フォルダ・複数項目のZIP、ゴミ箱・復元。
- サイトごとのフォルダ作成制限、ゲストアップロード受付、従来ゲスト領域の共同管理。
- ID/PASS・SAML・TOTP、管理者によるアカウント管理とCSV一括インポート。
- SQLite / SQL Server、Inproc / Redisによるサーバー側セッション。
- Local / Azure Blob Storageでのファイル保存、Azure App Service向けWebホスト。
- Razor、UIkit 3、TypeScript、SCSSによる画面。配信資産はローカルに同梱。

Azure App Service への導入手順も用意しています。DockerはローカルLinux QA用途で、本番の必須条件ではありません。


## ドキュメント

[公開ドキュメント](https://vehiclevisionjp.github.io/VehicleVision.Tools.FileCenter/) · [Windows で試す](docs/getting-started.md) · [操作ガイド](docs/user-guide.md)

| 対象 | 資料 |
| --- | --- |
| 利用者 | [操作ガイド](docs/user-guide.md) |
| アカウント管理者 | [CSVインポート仕様](docs/account-import.md) |
| 導入担当者 | [初期設定・SAML/GWS・DB・セッション構成](docs/deployment.md) |
| Azure構成 | [App Service・Blob・権限・証明書](docs/azure-storage.md) |
| 運用担当者 | [導入確認・バックアップ・復元・障害対応](docs/operations.md) |
| 開発者 | [開発・テスト・CI](docs/development.md)、[構成と権限・データ管理](docs/architecture.md) |
| ライセンス確認 | [著作権とライセンス](docs/licensing.md)、[NOTICE](NOTICE)、[LICENSE](LICENSE) |

## ローカルで起動する

Windows PowerShell 5.1またはPowerShell 7、Git、Node.js 24.15以降の24系または26以降、NuGet・npmへの接続が必要です。
Visual Studioは不要です。.NET SDKは `global.json` を参照し、`Setup` が必要に応じて導入します。

```powershell
git clone https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter.git
cd VehicleVision.Tools.FileCenter
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Setup
.\scripts\dev.ps1 Debug
.\scripts\dev.ps1 Run
```

新しいローカル設定では <http://localhost:18081/> を開きます。
`Debug` はlocalhost限定の設定を未作成時だけ用意し、既存設定は上書きしません。
実行中のターミナルでEnterを押すと正常終了します。

実行時の設定・データは `src/VehicleVision.Internal.vFileCenter/Local/` に作成します。
パスの基準と本番構成は[構成と運用](docs/deployment.md)を参照してください。

| 設定 | アプリ本体フォルダからの相対パス |
| --- | --- |
| 初期管理者情報 | `Local/App_VehicleVision.Internal.FileCenter/Config/Identity/InitialAdministrator.json` |
| Webサーバー設定 | `Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json` |
| PIN・上限・SMTP等 | `Local/App_VehicleVision.Internal.FileCenter/Config/FileCenter/Settings.json` |

初期管理者情報はユーザーが存在しない初回起動時に生成します。管理者ログインには `InitialAdministrator.json` を使います。
実行時識別子は互換性のため `VehicleVision.Internal.FileCenter` を継続使用します。コードと製品名は `vFileCenter` です。旧識別子・既存領域の自動移行処理はありません。

## 検証する

```powershell
.\scripts\dev.ps1 Verify
.\scripts\dev.ps1 Verify -Configuration Release
.\scripts\smoke.ps1 -Configuration Release
```

`Verify` はLint・整形・型チェック・フロントテスト・.NETテストを実行します。
`smoke.ps1` は隔離データを使い、ゲスト・PIN・認証・共有・CSV・ZIP等を実HTTPで確認します。
通常の `Local/` は使用しません。同じアプリ識別子のサーバーは停止してから実行してください。
SQL Server・Redisの実接続テストの指定方法、スキップ条件、CIの分担は[開発・テスト・CI](docs/development.md)にまとめています。

## 上流とライセンス

本体は[IPA-DN-FileCenter](https://github.com/IPA-CyberLab/IPA-DN-FileCenter)、共通処理は[IPA-DN-Cores](https://github.com/IPA-CyberLab/IPA-DN-Cores)を元にしています。
共通ライブラリは `src/VehicleVision.Internal.Cores` に統合しています。[整理内容と取り込み元](docs/cores.md)を参照してください。

元の著作権表示を維持し、PMCによる追加・改変部分もApache-2.0で提供します。
改変表示は `Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.` です。
日本語表記は「株式会社ピー・エム・シー ITソリューション事業部」です。
