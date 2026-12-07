# 開発・テスト・CI

[ドキュメント一覧](README.md) / [アプリケーション構成](architecture.md)

## 環境とプロジェクト

開発用の `scripts/dev.ps1` はWindows PowerShell 5.1 / PowerShell 7向けです。Git、Node.js 24.15以降の24系または26以降とnpm、NuGet・npmへの接続が必要です。
SDKの指定は [global.json](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/global.json)、.NET・npmの依存は各プロジェクトファイルと `package-lock.json` を正とします。
.NET SDKの更新対象はLTSリリースです。現行のLTSは .NET 10 です。LTSの更新は `global.json` とCIのビルド条件を揃えて行います。

```text
src/VehicleVision.Internal.vFileCenter/       Razor Webアプリ
  Controllers/                             ゲスト・共有・認証・管理のHTTP入口
  Data/                                    Identity・サイト・階層・共有のDBモデル
  Services/                                権限、ファイル、SAML、CSV、セッション
  Frontend/src/                            TypeScript・SCSS
  wwwroot/dist/                            生成した配信資産と依存ライセンス
src/VehicleVision.Internal.Cores/            FileCenter用共通ライブラリ
tests/VehicleVision.Internal.Cores.Tests/    共通処理の回帰
tests/VehicleVision.Internal.vFileCenter.Tests/  共有・認証・CSV・インフラの回帰
scripts/                                   セットアップ・ビルド・HTTP回帰
```

## コマンド

リポジトリのルートで実行します。`Setup` を最初に実行してください。

| コマンド | 処理 |
| --- | --- |
| `.\scripts\dev.ps1 Setup` | SDK確認・必要時の導入、npm ci、配信資産ビルド、NuGet復元。 |
| `.\scripts\dev.ps1 Debug` | 未作成時だけHTTP 18081・localhost限定の設定を作成し、Debugビルド。 |
| `.\scripts\dev.ps1 Run` | ビルドし、アプリ本体フォルダを基準に対話起動。Enterで停止。 |
| `.\scripts\dev.ps1 Build -Configuration Release` | フロント資産と.NETのReleaseビルド。 |
| `.\scripts\dev.ps1 Test` | フロント品質チェックと.NETテスト。 |
| `.\scripts\dev.ps1 Verify -Configuration Release` | フロント品質チェック、.NET全体再ビルド、回帰テスト。 |
| `.\scripts\smoke.ps1 -Configuration Release` | ビルド済みのReleaseを隔離フォルダへコピーし、実HTTP検証。 |

`Test` / `Verify` の結果は `TestResults/*.trx` に保存します。
SDK・NuGet・実行時データ・`node_modules` はGit管理対象外です。
直接 `dotnet` を使う場合、リポジトリ内SDKを導入した環境では `.dotnet/dotnet.exe` を使い、開発スクリプトと同じキャッシュ設定を使ってください。

VS Codeではリポジトリを開き、推奨C#拡張を有効にして **FileCenter (.NET 10)** をF5で起動します。
事前タスクが `Debug` を実行します。既存プロセスには **Attach to FileCenter** を利用できます。

## フロントエンド

`src/VehicleVision.Internal.vFileCenter/Frontend` で実行します。

```powershell
npm ci
npm run verify
npm run watch
```

| スクリプト | 処理 |
| --- | --- |
| `check` | TypeScript型チェック。 |
| `lint` | ESLint・Stylelint。 |
| `format:check` / `format` | Prettier確認 / 整形。 |
| `build` | 型チェックとesbuild・Sassによる配信資産生成、ライセンスコピー。 |
| `test` | buildとjsdomによる操作テスト。 |
| `verify` | lint、整形確認、test。 |
| `watch` | ソース変更時に再生成。型チェックは別途 `npm run check` で実行。 |

UIはUIkit 3、TypeScript、SCSSで構成します。JavaScriptの挙動は `data-` 属性とリスナーに置き、Razorにインラインハンドラーを追加しません。
共通のゲスト用ファイル選択は `Views/Shared/_UploadFiles.cshtml`、共有画面の選択操作は `Frontend/src/drive.ts` です。
テーマは `Frontend/src/styles/` に置きます。Clipboard APIを使えないHTTP環境では選択コピーへフォールバックします。

`wwwroot/dist/` は生成物もGit管理します。変更後は再生成したCSS・JS・ライセンス類を一緒にコミットしてください。
直接 `dotnet build` / `publish` してもnpmビルドは実行しません。CIは生成物を再ビルドし、差分が出ないことを確認します。

## テストの分担

| 対象 | 主な確認 |
| --- | --- |
| Cores | 文字列・ファイル・暗号互換・証明書・埋め込み資産等。 |
| 共有機能 | ユーザー・グループ権限、階層、重複名、ZIP、削除済み祖先、ゲストリンク。 |
| 認証・CSV | パスワード・ロック、TOTP・復旧コード、SAML署名・再利用、CSVプレビュー・一括適用・競合時の取り消し。 |
| 実接続 | SQL Serverのスキーマ・階層・権限、Redisの共有チケット・ログアウト。 |
| Blob・Webホスト | 非公開コンテナー、GUID保存・範囲読取、上限時の取り消し、従来ディレクトリ・メタデータ・競合、外部データルート・証明書設定。 |
| フロント | コピー、ファイル選択、二重送信抑止、メニュー、複数選択、確認取消。 |
| 実HTTP | ログイン・CSRF、階層・ZIP、CSV、共有解除、ゲスト受付、従来ゲスト共同管理、PINの正誤と認証境界。 |

SQL Server 1件・Redis 1件・Blob 7件の実接続テストは、それぞれの環境変数がなければスキップします。有効にする例は次のとおりです。

```powershell
$env:FILECENTER_TEST_SQLSERVER_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
$env:FILECENTER_TEST_REDIS_CONFIGURATION = 'localhost:6379'
$env:FILECENTER_TEST_BLOB_CONNECTION_STRING = 'UseDevelopmentStorage=true'
.\scripts\dev.ps1 Verify
```

接続先にテスト専用DBの作成・削除権限が必要です。SQL Serverテストは `FileCenterTest_<GUID>` のDBだけを削除し、Redisは固有のプレフィックスだけを使用します。
この接続文字列の証明書設定はローカル検証用です。本番の構成例は[構成と運用](deployment.md)を参照してください。
BlobテストにはAzurite 3.37.0のBlobサービス（localhost:10000）等を起動します。テストは `filecenter-test-<GUID>` コンテナーを作成・削除するため、本番用の接続文字列は使いません。Azure SDKのサービスAPI版はAzuriteで検証した `2026-06-06` に固定しています。

2026-10-29の基準では.NET 80件（共通27・FileCenter 53、全実接続を有効化）とフロント13件が成功しています。テスト追加時は実行結果を正としてください。

## Webホスト・BlobのHTTP回帰

Releaseビルド後に実行します。Blobを使わない確認では `-BlobStorage` を省きます。

```powershell
$env:FILECENTER_TEST_BLOB_CONNECTION_STRING = 'UseDevelopmentStorage=true'
.\scripts\smoke.ps1 -Configuration Release -ManagedHost -BlobStorage
# publish成果物から起動する場合（先にpublishしておく）
.\scripts\smoke.ps1 -Configuration Release -ManagedHost -PublishPath TestResults/publish
```

Webホストでは起動後の `/healthz`、標準入力を閉じても稼働すること、外部データルートを確認します。Blob保存でも従来の送信・暗号化・ZIP・同名上書き履歴と共有機能のHTTP操作を検証します。CIのLinux環境はAzuriteを使用し、AzureのマネージドID・RBAC・IISの実環境確認を代替しません。

## HTTP検証と画面撮影

同じアプリ識別子のサーバーが動作中なら、先に停止します。

```powershell
.\scripts\smoke.ps1 -Configuration Release -Serve -Port 18182
```

検証後は `TestResults/manual-session.json` に接続先と隔離環境のパスを記録し、デモを起動したままにします。
停止は `TestResults/stop-manual` の作成で行います。次のデモ起動前に停止マーカーを取り除いてください。
隔離環境には使い捨ての管理者情報・受付URL・テストファイルを含みます。`TestResults/` 全体をコミット・配布・CI成果物化しないでください。

取説の画像は `docs/images/` に保存します。パスワード、受付URL、削除コード、TOTPのQR・共有キー・復旧コードを表示した画面は収録しません。
画面の文言や導線を変更した場合は、[操作ガイド](user-guide.md)と対応するスクショも更新します。

## CIと依存更新

[GitHub Actions](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/.github/workflows/build-test.yml)はフロント品質、Windows Debug / Releaseのビルド・回帰・実HTTP、LinuxのSQL Server・Redis・Azurite実接続とBlobの実HTTPを担当します。Windows Releaseではpublish成果物からWebホストを起動して確認します。
Releaseではpublishに配信資産・ライセンスがあり、開発用 `Frontend`・`Local`・`Log` が混入しないことも確認します。テスト結果の保存はTRXのみ、保持期間は7日です。

[Dependabot](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/.github/dependabot.yml)はnpm・NuGet・Actionsを毎週月曜09:00（日本時間）に確認します。更新はCI結果と互換性を確認して取り込みます。
TypeScriptのメジャー更新はtypescript-eslintの対応範囲と併せて確認します。更新PRの取り込みはCI結果とレビューを確認して行います。
非推奨API警告は [Directory.Build.targets](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/Directory.Build.targets) でエラー扱いにしています。その他の既存解析警告は残っています。

## 共通資産の固定版検査

`node scripts/check-common.mjs`でvCommon認証・同期ツール・DesignReferenceトークン/書体/Google IconsとUIkit採用版を照合する。固定元は`vcommon.lock.json`、共有認証は`external/Authentication/.vcommon-source.json`、デザイン同期ツールは`external/DesignTools/SOURCE.json`に記録する。共有コードをアプリ側で直接改変せず、正本へ戻して固定版を更新する。

共通デザインのみを更新するときは、`designToolsCommit` に同期ツールの vCommon コミットを記録する。認証の固定元は `commit` を参照する。

デザイン資産の更新には`node external/DesignTools/scripts/design-sync.mjs --source <固定コミットを取得済みのDesignReference> --target src/VehicleVision.Internal.vFileCenter/wwwroot/design-reference`を使う。元のDesignReference作業ツリーのHEADや未コミット変更は同期元にしない。

## ドキュメントサイト

リポジトリのルートで`npm ci`、`npm run docs:build`を実行する。本文の正本は`docs/*.md`、出力は`docs/.vitepress/dist`。`docs/.vitepress/site`は生成物で直接編集しない。詳しい管理手順は[Pages設定](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/docs/.vitepress/README.md)を参照。GitHub Pagesは社内限定の`public=false`を配信前後に確認し、合わなければ配信しない。
## ログイン画面の局所HTTP検証

publish成果物に対して`./scripts/smoke.ps1 -Configuration Release -ManagedHost -PublishPath TestResults/publish -LoginUiMode both`を実行する。`both`・`password`・`sso`・`none`の4組合せで、提供する認証方式、非JSでの可視性、CSRF、入力エラー時の方式選択とユーザーID保持、パスワードの非再表示、拠点外POSTの拒否を確認する。合成SAMLのIdPは`.invalid`で、実テナントに接続しない。`-LoginUiMode`は一時試験専用で、常駐デモには使用しない。
