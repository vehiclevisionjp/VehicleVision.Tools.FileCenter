# パスキー（source実装・既定無効）

.NET 10 Identity の標準 `PasskeyHandler` で WebAuthn を検証し、本人の既存アカウントへパスキーを追加する。既定は無効。本番 Azure 配備・実 DB 変更・実端末登録は実施していない。検証結果は [Issue15](https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/issues/15) / [PR16](https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/pull/16) の CI と最終記録を参照し、合成認証器の成功を実端末受入と混同しない。

## 利用方法と制約

有効化された環境ではログイン画面に SSO / ID・パスワード / パスキーの共通タブを表示する。利用できない方式は表示しない。パスキーはユーザーIDを入力し、登録済み端末の本人確認でログインする。ユーザー名省略の discoverable login はこの版の対象外。ゲスト・PIN・SAML・ID/PASS の経路を保持する。ID/PASS は引き続き承認済み拠点 CIDR のみ利用できる。

既存の必須 TOTP をパスキーで省略しない。TOTP が有効なら署名確認後に専用画面で認証アプリまたはリカバリーコードを入力する。未設定なのに TOTP が必須のアカウントはパスキーではログインできない。従来の SSO / 許可された ID/PASS 経路から二要素認証を設定する。入力失敗・期限切れではパスキーからやり直す。パスキーの完了先は開始時に認証状態へ紐付けたアプリ内の保護画面です。戻り先が指定されていないか無効な場合は共有エクスプローラーへ戻ります。

アカウントメニューの「パスキー」で本人の一覧・登録・名前変更・削除を行う。有効化前の既存 Cookie は通常操作で保持するが、管理用の login session nonce がない場合は画面の案内に従い一度 logout / login する。登録名は100文字、登録数は20個まで。操作ごとに現在のパスワード（拠点内のみ）または既存パスキーによる fresh 再認証と、必要なら新しい TOTP / リカバリーコードを要求する。5分の一回限りの権限は操作と対象に固定し、別操作への流用、logout / 同じ本人の再 login 後の流用は拒否する。Cookie の sliding 更新や silent SAML は fresh の根拠にしない。

登録・名前変更・削除は SecurityStamp を更新し、全既存セッションと保留中のパスキー操作を失効する。操作した本人も logout するため再度ログインする。削除する端末以外の SSO / 許可された ID/PASS / 他の登録済みパスキーによる復旧手段を確認しておく。

**SAML 専用で、既存パスキーもパスワードもないアカウントには初回登録の fresh 経路がない。** SAML の再ログインだけを本人確認とみなさず、管理者代理登録・一時パスワード発行も追加していない。パスワードがある場合も初回登録は承認済み拠点で行う。パスキー API は JavaScript と対応ブラウザーの HTTPS 接続を必要とする。非 JS は通常の方式別見出しと既存ログイン、パスワード再認証後の名前変更・削除を維持する。

## セキュリティ境界

- RP と Origin は設定固定の exact HTTPS origin / exact DNS host。親ドメイン wildcard や RequestHost からの RP 決定を許さない。UV は required。native の署名検証を置き換えない。同期鍵を hardware-bound / 自動 MFA 達成とは呼ばない。
- POST は MVC antiforgery と exact Origin を要求する。フォーム / assertion サイズを制限する。CSP の緩和や inline script は追加しない。
- native state は DP 保護して DB に保持し、client へは opaque ticket だけを渡す。HttpOnly / Secure / SameSite Strict の専用 browser cookie、ユーザー、実 login session の nonce、purpose、期限、発行時 SecurityStamp に結合する。ログイン開始時のユーザー解決は server で行い、完了時の client username は採用しない。匿名開始後に別の login / logout を行った場合も、その browser の保留 state を DB から失効する。認証済み session で匿名ログインを重ねない。
- options 発行後の stamp 更新、無効化、lockout、credential 削除を検査する。ユーザー解決後の新しい stamp で古い assertion を有効化しない。署名 / TOTP 検証時点の snapshot で Cookie を作り、以後のアプリ policy も現 stamp を照合する。
- challenge は DB の条件付き DELETE で原子的に一回 consume する。署名失敗を後続 transaction の rollback で元に戻さない。2分の ceremony / 5分の fresh grant は期限を延長しない。同一 browser の保留 state は20件、全体5000件に制限する。期限切れは発行時と既存 cleanup で削除する。
- CredentialId はアプリ全体で一意。標準 store の無条件 global upsert を補強し、Serializable transaction 内で登録は create-only、assertion は existing-only、変更 / 削除は本人所有を要求する。他人への上書き・削除後の credential 復活を拒否する。
- Cookie 名、既存 users / roles、RuntimeApplicationId `VehicleVision.Internal.FileCenter`、DP keys、SAML SP は保持する。機能無効時にパスキー方式 Cookie を利用できない。

## logout と遅延 Cookie 更新

既存のキャッシュだけの ticket store は、sliding renew の Set が logout の Remove より後に完了するとセッションが再作成され得た。追加の `TicketRevocations` を永続的な失効の正本とする。logout は random ticket key の SHA-256 と失効時刻だけを unique INSERT で確定してから Inproc / Redis の payload を削除する。遅い renew が payload を後で書いても、Retrieve は取得後に権威 DB を照合して拒否する。単純な cache Get→Set の条件分岐には依存しない。

この table が一度導入された DB は `Enabled=false` に戻しても journal を引き続き参照する。UI / 新規パスキー操作の無効化と、既存 ticket の失効は別の境界である。運用アカウントには journal の SELECT / INSERT 権限が必要で、既存 Identity / ceremony / passkey への必要な権限も別途確認する。journal の読取 / 失効 INSERT エラー時は fail-closed とし、logout 成功を返さない。複数 App Service instance / Redis 利用時も全 instance が同じ権威 DB とこの版の store を使う。旧 store の instance と新 store の混在を安全な rolling deployment と扱わない。

tombstone は期限で自動削除しないため、logout / 無効 ticket に応じて小さな行が増える。backup / 容量監視へ含める。今回 cleanup / purge を追加しない。DB 復元時に journal だけを巻き戻す、table を落とす、旧 store に戻して Redis ticket を再利用する操作を切り戻しとして行わない。旧版へ戻す場合は全 ticket cache を別途失効する具体的な運用を受け入れてから実施する。schema 未導入の既存 DB は UI 無効のまま旧 cache 経路を維持するが、新しい session 失効保証の対象ではない。
## DB と設定の導入・切り戻し（運用者が別途実施）

既存アプリは `EnsureCreated` のみで自動 migration はない。v3 を有効にしても既存 Identity 列を短縮しない。新規 DB は追加テーブルを含むが、既存 DB は以下の operator-reviewed additive SQL が必要。アプリ起動時の有効化 preflight は読み取りだけで、schema 不足や global primary key 不備なら停止する。

1. 対象 Azure App Service、DB、鍵保存、RP/公開 Origin、TLS / 信頼プロキシ、復旧担当を決める。実資源や本番有効化の承認は source PR と分ける。App Service Plan / SQL Server・Azure SQL 方針は既存 Azure 文書に従う。
2. DB と DP keys をバックアップし復元を確認する。合成コピーで適用 / 既存 users・roles・long login keys・SAML・ID/PASS・TOTP・既存 Cookie 互換を検証する。
3. SQLite は [`deploy/sql/passkeys-sqlite.sql`](https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/blob/master/deploy/sql/passkeys-sqlite.sql)、SQL Server / Azure SQL は [`deploy/sql/passkeys-sqlserver.sql`](https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/blob/master/deploy/sql/passkeys-sqlserver.sql) を実 DB の既存 Id 型 / schema と照合して適用する。`AspNetUserPasskeys`、`PasskeyCeremonies`、`TicketRevocations` と index の追加のみで、users / keys の作り直しや既存列の ALTER はしない。SQL Server の CredentialId PK は NONCLUSTERED（1024 byte）。
4. Git 外の既存 Identity ディレクトリへ `Passkeys.json` を置く。例は有効化しない状態：

   ```json
   { "Enabled": false, "Origin": "https://vhub-fs.vehiclevision.jp", "RpId": "vhub-fs.vehiclevision.jp" }
   ```

   開発・検証環境では、その環境専用の HTTPS origin と DNS ホストを指定する。Origin に末尾 `/`、path、query は付けない。機能有効化は設定変更と再起動が必要。DB schema 検査、実 browser / 端末の登録・削除・必須 TOTP・本番 RP / proxy / Cookie 失効を受け入れてから利用可能とする。
5. 切り戻しは `Enabled=false` と旧ログイン方式での復旧を基本とする。追加テーブル / credential を即削除せず保存する。source を戻す場合も user / Cookie / keys と既存列の形を維持する。パスキーだけのユーザーを作らないため既存 SSO / IDPASS の復旧経路を先に確認する。

## 検証

CI の Linux native tests は合成 P-256 署名の attestation / assertion を標準ハンドラーへ渡し、UV / RP / Origin / challenge / signature / replay、発行後失効、cross browser、本人操作 / session / purpose、必須 TOTP を検査する。SQLite と disposable SQL Server の追加 migration は既存ハッシュ / stamp / 長い既存列を保持する。実 MVC HTTP は antiforgery / Origin / 実 Cookie / logout 再 login / 拠点外パスワード拒否を検査する。実端末・本番 RP・実 GWS・Azure 本番 DB は未確認。

## 根拠

- [vCommon Passkey 契約](https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon/blob/5e1e90afef6c96d5104383bc37f0d7b1fa59cdeb/docs/passkeys.md)
- [Microsoft 公式 .NET 10 案内](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys/?view=aspnetcore-10.0)
- [対象版 SignInManager](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Identity/Core/src/SignInManager.cs)
- [対象版 EF store](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Identity/EntityFrameworkCore/src/UserStore.cs)
