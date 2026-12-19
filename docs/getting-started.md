# Windows で vFileCenter を試す

ローカル環境でアプリを起動し、テスト用ファイルを送受信してみましょう。招待メールやリンクを受け取った方は、インストールせずに [操作ガイド](user-guide.md) から始められます。

## 1. 環境を準備する

Windows PowerShell 5.1 または PowerShell 7、Git、Node.js（24.15 以降の 24 系または 26 以降）を用意します。セットアップには NuGet と npm への接続が必要です。.NET 10 SDK のバージョンは `global.json` で指定しており、必要に応じてセットアップ時に導入されます。

## 2. ソースを取得して起動する

PowerShell で次のコマンドを順番に実行します。

```powershell
git clone https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter.git
cd VehicleVision.Tools.FileCenter
.\scripts\dev.ps1 Setup
.\scripts\dev.ps1 Debug
.\scripts\dev.ps1 Run
```

新規の環境ではブラウザーで `http://localhost:18081/` を開きます。`Debug` は設定がないときにローカル専用の設定を作ります。既存の設定がある場合は、[設定ファイル](deployment.md) でポートを確認してください。

## 3. 送受信を確認する

1. [初回管理者の設定](deployment.md) を確認してログインします。
2. 「ファイルを送る」でテスト用の小さなファイルを選び、アップロードします。
3. 同じ PC のプライベートブラウズで招待コード入りの URL を開き、ファイルを取得できることを確認します。
4. 「URL 管理」でリンクを削除し、同じ URL が使えなくなることを確かめます。

ローカル用の URL は別の PC からは利用できません。終了時は起動したターミナルで Enter キーを押します。

## サーバーに導入する前に

[認証と保存先](deployment.md)、[バックアップと復旧](operations.md) を確認します。初期管理者情報や設定ファイルをソースと一緒に公開しないでください。
