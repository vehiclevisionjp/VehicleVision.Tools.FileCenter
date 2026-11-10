# ID/PASSログインの接続元制限

ID/PASSは承認済み拠点IPからだけ許可する。拠点外、設定未作成・空、接続元不明は拒否する。SAMLログインとゲスト/PIN経路はこのID/PASS制約から独立させ、各経路の既存の認証・権限確認を維持する。

ここでいうID/PASSは共有エクスプローラーや管理機能へ入るアプリのローカルアカウント認証。受取ファイルごとに発行する暗号化・ダウンロード認証情報、簡易PIN、ゲスト受付URLは別の共有機能であり、本体の認証済みユーザーや管理権限を作らない。

共通ガードはvCommonの`authentication`モジュールを固定SHAで`external/Authentication`へ取り込む。出典は`.vcommon-source.json`で検査する。

## 設定

Git外の`Local/App_VehicleVision.Internal.FileCenter/Config/Identity/LocalPasswordAccess.json`に設定する。

```json
{
  "AllowedNetworks": [],
  "TrustedProxies": [],
  "ForwardLimit": 1
}
```

空の例はID/PASSを許可しない。`AllowedNetworks`には実際の承認済みIPまたは正規CIDRを入れる。`TrustedProxies`には入口の正規IPアドレスだけを明示する。CIDRの拠点範囲と、プロキシを信頼する範囲は別のもの。転送段数`ForwardLimit`は1〜8の実構成に固定する。

環境変数`FILECENTER_LOCAL_PASSWORD_ALLOWED_CIDRS`と`FILECENTER_TRUSTED_PROXY_IPS`でもカンマ/セミコロン区切りで指定でき、指定された場合はファイルより優先する。環境変数の明示空欄も許可なしとして扱う。変更はプロセス再起動時に読み込む。JSON・環境変数・許可CIDRの実値をGitへ登録しない。

初回導入は公開前に承認済み拠点CIDRを配置する。あるいは既存アカウントに対応するGWS SAML設定を用意する。生成された初期管理者パスワードを知っているだけでは、未設定の接続元制限を迂回できない。

## サーバー側の検証

- ログイン画面は許可外でID/PASS欄を表示しない。認証POST側でもユーザー検索・パスワード照合の前に403へ拒否し、許可外からの試行でアカウントをロックしない。
- ID/PASSから始めたTOTP/回復コード継続も拠点内だけ許可する。SAMLから始めた継続は、サーバーが保護した二段階Cookieの方式印で区別する。要求パラメーターやIdPの任意Claimで方式を選ばない。
- ローカル認証の既存Cookieは各要求で接続元を再判定する。方式印がない旧Cookieや不明・重複の印はローカル扱いとし、拠点外では認証状態を解除する。SAML Cookieでもユーザー無効化・SecurityStamp・権限/TOTPの検証は省略しない。
- パスワード変更やTOTP設定によるCookie再発行でも、検証済みの認証方式を引き継ぐ。Identityの1分周期のSecurityStamp再検証が成功した時も、旧Cookieの認証方式とMFA結果だけを新principalへ引き継ぎ、古い権限や任意Claimはコピーしない。失効・無効ユーザーの拒否は維持する。

Cookie名とData Protection鍵は改名で変更しない。ただし新しい方式印がない旧Cookieは、SAML由来であっても拠点外では安全側で解除され、改めてSSOする必要がある。切替時にはこの再ログインを案内し、アカウント・鍵・既存データの初期化で対処しない。

## 転送ヘッダー

Coresの広いprivate subnetを信頼する既定転送設定は、このアプリでは使用しない。`TrustedProxies`へ明示したIPからの要求だけにASP.NET Coreの転送処理を適用する。未指定の送信者や接続元不明の要求は、偽装されたX-Forwarded-Forで許可IPになれない。

IIS/App Serviceや`ASPNETCORE_FORWARDEDHEADERS_ENABLED`等が自動登録する汎用の転送処理も、DIの既定optionsでは無効にする。アプリの送信元ゲートを通った明示プロキシだけが専用optionsで転送値を解決する。PaaS移行時には入口のIP・段数・HTTPS転送の実構成を必ず確認する。

信頼するプロキシから来ても、転送情報がない・不正・解決できない場合は、プロキシ自体のIPを利用者の拠点IPとして扱わない。段数不足で別の既知プロキシIPに止まる場合も未解決とし、拠点CIDRに含まれていても許可しない。実公開入口ではヘッダーを正しく上書きし、バックエンドへの直接アクセスを制限する。Azure PaaSではプラットフォームの入口・転送処理を含む実機確認も行う。

## 検証

`DriveLocalPasswordAccessTests`は合成IP・合成ユーザーで、未設定拒否、偽XFF・偽チェーン・不正・不明の接続元、パスワード照合到達前の拒否、TOTP継続、旧ローカルCookieの拒否、SAML・匿名ゲスト経路を確認する。実GWSテナントや本番データは使用しない。本番の入口ごとの接続元解決は、実機受入で別途確認する。
