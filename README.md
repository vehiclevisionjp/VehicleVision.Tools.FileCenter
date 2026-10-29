# VehicleVision.Internal.FileCenter

IPA-DN-FileCenter を元にした VehicleVision 用のファイル共有システムです。
本体と、FileCenter に必要な機能に絞った共通ライブラリを同じリポジトリで管理します。

## 構成

```text
src/
  VehicleVision.Internal.FileCenter/    Web アプリケーション
  VehicleVision.Internal.Cores/         ファイル・認証・暗号・メールなどの共通処理
    Basic/
    Web/
    Views/
tests/
  VehicleVision.Internal.Cores.Tests/   共通処理の回帰テスト
  VehicleVision.Internal.FileCenter.Tests/  共有・認証・CSV・DB/セッションの回帰テスト
scripts/dev.ps1                        セットアップ・ビルド・テスト
.vscode/                               F5 デバッグ設定
```

ソリューションは `VehicleVision.Internal.FileCenter.sln`、ターゲットは `.NET 10` です。
名前空間は `VehicleVision.Internal.FileCenter` と `VehicleVision.Internal.Cores` に統一しています。

## セットアップと検証

Windows PowerShell 5.1 または PowerShell 7、Git、Node.js 24 以降（npm 同梱）、NuGet・npm へのネットワーク接続が必要です。
Visual Studio のインストールは不要です。

```powershell
git clone https://github.com/vehiclevisionjp/VehicleVision.Internal.FileCenter.git
cd VehicleVision.Internal.FileCenter
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Setup
.\scripts\dev.ps1 Verify
.\scripts\dev.ps1 Verify -Configuration Release
```

`Setup` は `global.json` 指定の SDK 10.0.403 を使用します。
同じ SDK が未導入ならリポジトリ内の `.dotnet` にインストールします。
SDK・NuGet キャッシュ・実行時データは Git 管理対象外です。
`Verify` は全体を再ビルドして回帰テストを実行し、`TestResults/` に結果を保存します。
GitHub Actions は Linux でフロントの Lint・整形・型チェック・13件の振る舞いテストと配信資産の再現性を確認します。
Windows の Debug / Release では.NETテスト（共通27件・共有機能41件）と、隔離データによる実HTTPの回帰テストを実行します。SQL Server・Redisの実接続テストはLinuxの専用CIでも実行します。ローカルで接続情報を省略した場合は2件をスキップします。
Releaseでは配信資産がpublish先に含まれ、開発用ファイルが混入しないことも確認します。

`scripts/smoke.ps1 -Configuration Debug` はビルド後に単独でも実行できます。
ファイルの送受信、ゲスト領域、CSRF保護、緊急削除を一時的な `TestResults/smoke-*` 環境で確認し、通常の `Local/` は使用しません。
画面確認用に起動を保つ場合は `-Serve -Port 18182` を指定します。`TestResults/stop-manual` を作成すると正常終了します。
テスト環境には使い捨ての認証情報やアップロードデータを含むため、CIの保存対象は `*.trx` のみに限定しています。

Dependabotは毎週月曜日の日本時間09:00にnpm・NuGet・GitHub Actionsを確認します。
互換範囲の更新はグループ化し、メジャー更新は個別に確認します。
npm依存の更新時は `npm run verify` を実行して `wwwroot/dist/` もコミットしてください。
TypeScriptは `typescript-eslint` の対応範囲に固定しています。メジャー更新は両者の互換性を確認して手動で行います。

## フロントエンド

Razor の画面を UIkit 3、TypeScript、SCSS で構成しています。jQuery、Bootstrap、Bulma、Buefy、Bulma Extensions への依存はありません。
CSS、JavaScript、SVGアイコン、JSON 構文強調はすべてローカル配信し、外部 CDN への接続は不要です。

- ソース: `src/VehicleVision.Internal.FileCenter/Frontend/src/`
- ファイル選択 UI: `Views/Shared/_UploadFiles.cshtml`
- 配信ファイル: `wwwroot/dist/`（生成物・ライセンスを Git 管理）

`Setup` は `npm ci` とフロントエンドビルドを実行します。`Build` / `Debug` / `Run` もビルドし、`Verify` / `Test` は型チェックとフロントエンドの回帰テストを含みます。
直接 `dotnet build` / `dotnet publish` する場合は Git 管理された配信ファイルを使用します。フロントを変更した際は、生成物も更新してください。

`Frontend` ディレクトリでの操作:

```powershell
npm ci
npm run build   # TypeScript の型チェック、JS バンドル、SCSS生成
npm test        # コピー、ファイル選択、連続送信、キーボード操作の回帰テスト
npm run verify  # ESLint・Stylelint・Prettier・型チェック・全フロントテスト
npm run watch  # 保存時に再生成（型チェックは npm run check）
```

挙動は `data-` 属性とイベントリスナーで指定し、Razor 内に JavaScript を記述しません。
テーマは `Frontend/src/styles/site.scss` で変更します。
コピーは Clipboard API を優先し、HTTP の社内環境では選択コピーへフォールバックします。
フォームの検証は既存のサーバー側検証を維持しています。
UIkit の導入方法: https://getuikit.com/docs/sass

## VS Code でデバッグ

1. このリポジトリのルートフォルダを VS Code で開きます。
2. 推奨拡張の **C#（Microsoft / ms-dotnettools.csharp）** を有効にします。
3. 初回は上記の `Setup`、またはタスク **FileCenter: setup** を実行します。
4. `Program.Main` やコントローラーにブレークポイントを置き、**FileCenter (.NET 10)** を選択して **F5** を押します。
5. 新規設定では <http://localhost:18081/> を開きます。

F5 の事前タスクが Debug ビルドと初回のローカル設定作成を行います。
初回設定は HTTP 18081・localhost 限定・開発モードです。既存設定は上書きしません。
動作中のプロセスへ接続する **Attach to FileCenter** も用意しています。
統合ターミナルで Enter を押すとサーバーを正常終了できます。

## コマンドで起動

```powershell
.\scripts\dev.ps1 Debug   # Debug ビルドと、未作成の場合のみローカル設定を用意
.\scripts\dev.ps1 Run
```

設定と保存データは `src/VehicleVision.Internal.FileCenter/Local/` に作成されます。
実行時のアプリ識別子は `VehicleVision.Internal.FileCenter` です。

- Web 設定と初期管理者パスワード: `Local/App_VehicleVision.Internal.FileCenter/Config/AppSettings/WebServer.json`
- アプリ設定: `Local/App_VehicleVision.Internal.FileCenter/Config/FileCenter/Settings.json`

旧識別子の設定フォルダーを自動移行する処理はありません。
新規のローカル設定を作らずに起動した場合の既定ポートは HTTP 80 / HTTPS 443 です。

## 共通ライブラリと上流

共通ライブラリは `src/VehicleVision.Internal.Cores` に統合しました。
上流由来のサンプル、開発ツール、DB・JSON-RPC・AI・動画音声・VPN などの未使用実装は削除しています。
FileCenter が使うアップロード、ダウンロード、アクセス制限、認証、通知、統計の処理を残しています。

出典・ライセンス・移行時の動作変更は [docs/cores.md](docs/cores.md) を参照してください。
本体の取り込み元は [IPA-DN-FileCenter](https://github.com/IPA-CyberLab/IPA-DN-FileCenter)、
共通ライブラリの取り込み元は [IPA-DN-Cores](https://github.com/IPA-CyberLab/IPA-DN-Cores) です。
上流更新は配置と名前空間の差分を確認して移植し、Debug / Release で検証してください。

非推奨 API 警告はビルドエラーとして扱います。その他の既存コードの解析警告は残っています。
## 検証結果

2026-10-29、Windows / SDK 10.0.403 で確認しました。

- Debug / Release: 全体ビルド成功、各 68 テスト成功（SQL Server・Redisの接続情報あり）、失敗・スキップ 0。
- 非推奨 API 警告 0、NuGet の既知の脆弱性 0（間接依存を含む）。
- VS Code の事前タスク `Debug` が成功し、起動用ファイルを生成。
- アップロード・ゲスト領域作成・緊急削除・設定画面へのアクセスは HTTP 200。
- ファイルをアップロードしてダウンロードし、内容の一致を確認。
- Enter で正常終了（終了コード 0）。
## 著作権とライセンス

ベースおよび本Forkの追加・改変部分はApache-2.0です。元の著作権表示を維持し、PMCの改変部分は `Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.` と表示します。
詳細は [NOTICE](NOTICE) と [著作権とライセンス](docs/licensing.md) を参照してください。

## 共有エクスプローラーと認証

ユーザー・グループ単位の共有、階層フォルダ、同一名の項目、複数選択・フォルダのZIP、ゴミ箱・復元、ゲスト受付と従来ゲスト領域の共同管理を提供します。サイトごとにフォルダ作成を制限できます。

ID/PASS・SAML・TOTP、管理者によるユーザー管理とCSV一括インポートに対応します。GWSのCSV列名に対応し、OIDCやGoogle APIによる同期は導入していません。DBはSQLite / SQL Server、サーバー側セッションはInproc / Redisから選べます。

- [スクリーンショット付き操作ガイド](docs/user-guide.md)
- [初期設定・SAML/GWS・SQL Server・Redis・バックアップ](docs/deployment.md)

GWSの実テナント接続は公開HTTPSホストとIdP証明書を設定して確認してください。旧識別子・既存ゲスト領域の自動移行は行いません。
