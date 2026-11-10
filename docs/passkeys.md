# パスキー（実装中・既定無効）

このsourceは.NET10 Identityの標準PasskeyHandlerによる検証と、本人の既存アカウントに追加する方式を準備する。Azure配備・実DB変更・実端末登録は行っていない。登録/管理/ログインのflowとUIは実装中で、完成・利用可能とは扱わない。

## 確定する境界

- `Identity/Passkeys.json`の既定はEnabled=false。固定HTTPS Originとそのexact DNS RPを明示し、RequestHostからRPを選ばない。登録/assertionともUV required。
- 標準UserStoreのglobal upsertを無条件に使わず、serializable transactionでcredential所有者と存在を確認する。登録はcreate-only、assertion更新はexisting-onlyとし、他人のcredential上書き・削除後の復活を拒否する。
- 標準SignInManagerのpasskey状態Cookieは既存TOTPと同領域なので、このアプリは署名検証を標準IPasskeyHandlerへ委譲し、専用cookie・DP保護state・DB原子consumeを使う。登録/login/fresh再認証・ユーザー・session・SecurityStamp・期限を混同しない。
- パスキーを自動的にMFA達成と認めない。既存の必須TOTP continuationを維持する。
- 追加/改名/削除は5分以内の本人fresh再認証と一回のpurpose別grantを要求する。cookie更新やsilent SAML callbackはfreshの証拠にしない。SAML-onlyかつ既存key/passwordがない場合は初回登録を迂回できず、現時点は利用可能なfresh経路がない制約として扱う。管理者代理登録や一時password付与は追加しない。
- 既存ユーザー/roles、cookie名、RuntimeApplicationId、Data Protection鍵、SAML、拠点CIDR限定ID/PASSを保持する。UIは最新vHubに基づくSSO/IDPASS/Passkey3タブの共通部品を採用する。

## DB導入

既存アプリはEnsureCreatedのみでschemaの自動更新はない。既存Identity列の型/長さを保持し、passkeyとceremony用の追加schemaを明示する。sourceテストは合成DBだけを使い、本番へmigrationを自動適用しない。必要schemaの詳細・導入手順はflow完成前にここへ追加する。

## 根拠

- [vCommon Passkey契約](https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon/blob/main/docs/passkeys.md)
- [Microsoft公式.NET10案内](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys/?view=aspnetcore-10.0)
- [対象版SignInManager](https://github.com/dotnet/aspnetcore/blob/v10.0.14/src/Identity/Core/src/SignInManager.cs)
- [対象版EF store](https://github.com/dotnet/aspnetcore/blob/v10.0.14/src/Identity/EntityFrameworkCore/src/UserStore.cs)
