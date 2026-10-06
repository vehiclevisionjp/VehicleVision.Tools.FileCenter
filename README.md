# IPA-DN-FileCenter

VehicleVision での改変用 Fork。Windows / PowerShell から、サブモジュールを含めてビルド・テストできます。

## リポジトリ

- 本体: https://github.com/pmc-ko/IPA-DN-FileCenter
- サブモジュール: https://github.com/pmc-ko/IPA-DN-Cores
- 元リポジトリ: https://github.com/IPA-CyberLab/IPA-DN-FileCenter
- Cores 元リポジトリ: https://github.com/IPA-CyberLab/IPA-DN-Cores

`.gitmodules` は Cores の Fork を参照します。Cores のバージョンは元の本体が指定した
`b7fb0d79471ffb9dd820d339226914ba6f3fd6b6` に固定しています。
再帰取得を確認した時点では、サブモジュールはこの 1 件で、さらに内側のサブモジュールはありません。

## セットアップ

Git、Windows PowerShell 5.1 または PowerShell 7、GitHub / NuGet へのネットワーク接続が必要です。
管理者権限や Visual Studio のインストールは不要です。

```powershell
git clone --recurse-submodules https://github.com/pmc-ko/IPA-DN-FileCenter.git
cd IPA-DN-FileCenter
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Setup
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Verify
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1 Verify -Configuration Release
```

既にこの作業フォルダを開いている場合は、`Setup` 以降を実行してください。
`Setup` はサブモジュールを再帰取得し、`global.json` 指定の .NET SDK 6.0.428 を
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

## 改変とサブモジュールの更新

本体の `origin` は Fork、`upstream` は元リポジトリとして使用します。
新規 clone では必要に応じて upstream を追加してください。

```powershell
git remote add upstream https://github.com/IPA-CyberLab/IPA-DN-FileCenter.git
git switch -c feature/my-change
```

サブモジュールは独立した Git リポジトリです。新規 clone / `submodule update` 後は
detached HEAD になるため、Cores を改変する前に現在の固定コミットからブランチを作ります。

```powershell
git -C submodules/IPA-DN-Cores switch -c feature/my-cores-change
# Cores の変更を commit し、先にその Fork へ push
git -C submodules/IPA-DN-Cores add <changed-files>
git -C submodules/IPA-DN-Cores commit -m "Describe Cores changes"
git -C submodules/IPA-DN-Cores push -u origin feature/my-cores-change
# 本体側で参照コミットを更新し、commit / push
git add submodules/IPA-DN-Cores
git commit -m "Update Cores submodule"
```

通常の同期には `git submodule update --init --recursive` を使います。
`--remote` は Cores の最新ブランチへ参照を進めるため、意図的な依存更新時だけ使用します。

## 検証結果と制約

2026-10-06、Windows 上のリポジトリ内 SDK 6.0.428 で以下を確認しました。

- Debug / Release の全体ビルド: 成功（エラー 0）。
- Cores 既存単体テスト: 両構成とも 17 件成功、失敗・スキップ 0。
- 本体の localhost:18081 起動: HTTP 200、フォームの描画と Enter による正常終了を確認。
- `Startup.cs` に元からある旧 API 使用警告 `CS0618` が 1 件残ります。

対象は元コードと同じ `net6.0` です。.NET 6 はサポート終了済みなので、
本番利用に向けたランタイム・依存パッケージの更新は別途必要です。

