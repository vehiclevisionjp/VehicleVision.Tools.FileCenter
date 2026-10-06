# VehicleVision.Internal.FileCenter

IPA-DN-FileCenter を元にした VehicleVision 用リポジトリ。IPA-DN-Cores のソースを本体に統合しており、
通常の clone だけで Windows / PowerShell からビルド・テストできます。

## リポジトリ

- 本体: https://github.com/pmc-ko/VehicleVision.Internal.FileCenter
- 取り込み済み Cores: `vendor/IPA-DN-Cores/`
- 元リポジトリ: https://github.com/IPA-CyberLab/IPA-DN-FileCenter
- Cores 元リポジトリ: https://github.com/IPA-CyberLab/IPA-DN-Cores

Cores は元の本体が指定した `b7fb0d79471ffb9dd820d339226914ba6f3fd6b6` の
全追跡ファイルを Git subtree で取り込んでいます。サブモジュールはありません。
取り込み元・ライセンス・更新方法は [vendor/README.md](vendor/README.md) を参照してください。

## セットアップ

Git、Windows PowerShell 5.1 または PowerShell 7、GitHub / NuGet へのネットワーク接続が必要です。
管理者権限や Visual Studio のインストールは不要です。

```powershell
git clone https://github.com/pmc-ko/VehicleVision.Internal.FileCenter.git
cd VehicleVision.Internal.FileCenter
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Setup
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Verify
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Verify -Configuration Release
```

既にこの作業フォルダを開いている場合は、`Setup` 以降を実行してください。
`Setup` は `global.json` 指定の .NET SDK 6.0.428 を
リポジトリ内の `.dotnet` にインストールして依存パッケージを復元します。
SDK / キャッシュ / 実行時データは Git 管理対象から除外しています。

## ビルド・テスト

```powershell
.\scripts\dev.ps1 Build
.\scripts\dev.ps1 Test
.\scripts\dev.ps1 Verify -Configuration Release
```

`Verify` はソリューション全体を再ビルドし、Cores の既存 xUnit テストを全件実行します。
ソリューションに `Dev.UnitTests` を追加したため、Visual Studio でもテストを検出できます。
実行結果は `TestResults/cores-Debug.trx` または `cores-Release.trx` に保存します。
GitHub Actions も Windows 上で Debug / Release のビルドとテストを実行します。

FileCenter 本体には元々専用の自動テストプロジェクトがありません。
Cores の `Dev.Test` は各種サービス・ネットワークの手動実験用プログラムであり、
自動実行する単体テストは `Dev.UnitTests` です。

## 起動

```powershell
.\scripts\dev.ps1 Run
```

本体をビルドして `/notelnet Daemon Test` モードで起動します。Enter で停止します。
`/notelnet` はデーモンの外部向けログ閲覧ポートを無効化します。
設定・保存データは `IPA-DN-FileCenter/Local/` に作成されます。
Web サーバー設定は `Local/App_IPA.DN.FileCenter/Config/AppSettings/WebServer.json`、
アプリ設定は `Local/App_IPA.DN.FileCenter/Config/FileCenter/Settings.json` です。
初期管理パスワードは `WebServer.json` に生成されます。
既定の HTTP / HTTPS ポートは 80 / 443 です。

開発用に localhost:18081 の HTTP のみにする場合、初回起動前に以下の設定を作成できます。
既存設定がある場合は、その `Root` 内の該当項目を編集してください。

```powershell
$configDir = '.\IPA-DN-FileCenter\Local\App_IPA.DN.FileCenter\Config\AppSettings'
New-Item -ItemType Directory -Force $configDir | Out-Null
@{
    Root = @{
        HttpPorts = '18081'
        HttpsPorts = ''
        LocalHostOnly = $true
        IsDevelopmentMode = $true
    }
} | ConvertTo-Json -Depth 5 | Set-Content "$configDir\WebServer.json" -Encoding UTF8
```

起動後、`http://localhost:18081/` でアップロード画面を開きます。

## 改変と Cores の更新

本体の `origin` はこのリポジトリ、`upstream` は元リポジトリとして使用します。
新規 clone では必要に応じて upstream を追加してください。

```powershell
git remote add upstream https://github.com/IPA-CyberLab/IPA-DN-FileCenter.git
git switch -c feature/my-change
```

Cores は本体と同じ Git リポジトリで管理します。
`vendor/IPA-DN-Cores/` 内のソースを直接編集し、本体の変更と同じ commit に含められます。

```powershell
.\scripts\dev.ps1 Verify
git add IPA-DN-FileCenter vendor/IPA-DN-Cores
git commit -m "Describe FileCenter and Cores changes"
git push -u origin feature/my-change
```

通常の同期は `git pull` だけで完了します。
Cores の元リポジトリから更新を取り込む場合は、[vendor/README.md](vendor/README.md) の
`git subtree pull --squash` を使用し、競合の確認と Debug / Release の検証を行ってください。

既存のサブモジュール構成から更新した作業フォルダでは、旧 `submodules/IPA-DN-Cores/` が
未追跡フォルダとして残る場合があります。編集内容がないことを確認してから退避してください。
この作業フォルダの旧ツリーとビルド成果物は `.tools/IPA-DN-Cores-worktree/` に退避済みです。

## 検証結果と制約

2026-10-06、Windows 上のリポジトリ内 SDK 6.0.428 で以下を確認しました。

- Debug / Release の全体ビルド: 成功（エラー 0）。
- Cores 既存単体テスト: 両構成とも 17 件成功、失敗・スキップ 0。
- 本体の localhost:18081 起動: HTTP 200、フォームの描画と Enter による正常終了を確認。
- `Startup.cs` に元からある旧 API 使用警告 `CS0618` が 1 件残ります。

対象は元コードと同じ `net6.0` です。.NET 6 はサポート終了済みなので、
本番利用に向けたランタイム・依存パッケージの更新は別途必要です。

