# VehicleVision.Internal.Cores

[ドキュメント一覧](README.md)

FileCenter 専用の共通ライブラリです。`src/VehicleVision.Internal.Cores` の 1 プロジェクトに統合し、
本体とテストはこのプロジェクトを直接参照します。`vendor`、共有プロジェクト、Lib.Full の二重ビルドは廃止しました。

## 残している機能

- アップロード先のファイルシステム、ZIP、パス処理、ログ、統計。
- Web サーバーの起動・停止、HTTP、DNS、TLS、証明書・暗号処理。
- Cookie 認証、設定フォーム、ダウンロード用のログブラウザー。
- JSON と永続設定、SMTP 通知など、FileCenter が利用する共通処理。

## 削除した実装

サンプル、実験用プログラム、開発ツール、SQL / Hadb、JSON-RPC、遠隔デーモン管理、
AI・動画・音声処理、画像変換、VPN・WideTunnel・速度測定、BGP データ取得・コンパイル、
自己更新、未使用のデモ画面を削除しました。関連する NuGet 参照と埋め込みリソースも整理しています。
一般的な IP アドレス・サブネット・名前解決処理は本体側の依存関係として残しています。

## .NET 10 への移行

- Web サーバーの起動は Generic Host、証明書の読み込みは `X509CertificateLoader`。
- 暗号処理は BouncyCastle.Cryptography。旧 PKCS#12 パッチは廃止。
- HTTP は `HttpClient`、SMTP は MailKit。
- TLS は OS の既定ポリシーと必須暗号化を使用し、情報は `NegotiatedCipherSuite` で取得。
- Razor はビルド時にコンパイル。開発時の更新は `dotnet watch` を使用。
- `BinaryFormatter` を明示指定するバイナリ変換は利用不可。既定のディープクローンは継続利用可能。

以前の TLS 1.0/1.1 の強制有効化と証明書検証の無条件スキップは廃止しました。
独自 CA を使う接続では、OS の信頼ストアへ正しく CA を登録してください。
TLS ログの旧アルゴリズム・強度フィールドは `CipherSuite` に統一しています。
旧ライブラリ全体の公開 API との互換性は維持せず、FileCenter の利用範囲に絞っています。

`Directory.Build.targets` で、.NET 10 の非推奨 API 警告をビルドエラーにしています。
テストではファイル・文字列・クローン処理に加えて、PKCS#12、CSR、埋め込み証明書、
コンパイル済みログイン画面、SMTP の日本語 MIME メッセージを検証します。

## 出典とライセンス

- 元リポジトリ: https://github.com/IPA-CyberLab/IPA-DN-Cores
- 当初の取り込み元: `b7fb0d79471ffb9dd820d339226914ba6f3fd6b6`
- 当初の取り込み日: 2026-10-06（Git subtree）
- 整理日: 2026-10-28
- ライセンス: Apache-2.0。`src/VehicleVision.Internal.Cores/LICENSE` と各ソースの著作権表示を維持しています。

上流とは配置・名前空間・機能範囲が異なるため、更新は変更内容を確認して必要な部分を移植してください。
旧構成向けの `git subtree pull` をそのまま適用する運用は終了しました。
