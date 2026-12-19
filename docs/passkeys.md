# パスキーの設定

パスキーを使うと、登録した端末で本人確認を行ってログインできます。既定では無効です。管理者が設定した後、利用者が既存のアカウントに端末を登録します。

## 登録する前に

- HTTPS で接続し、パスキー対応のブラウザーで JavaScript を有効にします。
- 初回登録には、許可されたネットワークからのパスワード認証が必要です。SSO だけで利用していてパスワードも登録済みのパスキーもない場合は、管理者にご相談ください。
- 端末を紛失したときに備え、別の端末のパスキーや SSO など、他のログイン方法を確認してください。

## 登録とログイン

1. アカウントの「パスキー」を開きます。有効化される前からログインしている場合は、一度ログアウトして入り直してください。
2. 登録を選び、パスワードまたは登録済みパスキーで本人確認を行います。追加の認証を求められたら、認証アプリのコードまたはリカバリーコードを入力します。
3. 端末の案内に従い、後で識別できる名前を付けます。名前は 100 文字以内、登録は 1 アカウントにつき 20 件までです。
4. 登録後は再ログインが必要です。ログイン画面で「パスキー」を選び、ユーザー ID を入力して端末で本人確認を行います。

登録、名前の変更、削除を行うと、そのアカウントのすべてのセッションが終了します。削除前には必ず別の方法でログインできることを確認してください。

## 管理者向けの設定

### ドメインと保存先を決める

公開する HTTPS の URL と、パスキーの登録先を識別する RP ID を決めます。RP ID にはホスト名だけを指定します。開発環境と本番環境では、それぞれの URL を使ってください。

データベースと ASP.NET Core Data Protection の鍵をバックアップし、復元できることを確認します。既存ユーザー、グループ、ログイン方法を引き継げるか、先に検証用のコピーで試してください。

### データベースを準備する

利用中のデータベースに合わせて、次の SQL と既存のテーブル定義、特にユーザー ID の型を照合します。

- [SQLite 用の SQL](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/deploy/sql/passkeys-sqlite.sql)
- [SQL Server・Azure SQL 用の SQL](https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter/blob/master/deploy/sql/passkeys-sqlserver.sql)

追加対象は `AspNetUserPasskeys`、`PasskeyCeremonies`、`TicketRevocations` とそのインデックスです。既存のアカウントや鍵を作り直す必要はありません。

### 設定して動作を確認する

[設定ファイルの保存先](deployment.md) にある `Identity` ディレクトリに `Passkeys.json` を作ります。次の例は無効の状態です。

```json
{ "Enabled": false, "Origin": "https://files.example.com", "RpId": "files.example.com" }
```

1. `Origin` と `RpId` を導入先に置き換えます。`Origin` に末尾のスラッシュ、パス、クエリは含めません。
2. 別の方法で管理者がログインできることを確認し、`Enabled` を `true` に変更して再起動します。
3. 実際の端末で登録、ログイン、名前変更、削除を試します。削除したパスキーが使えないことと、他のログイン方法が利用できることを確認します。
4. 問題が発生したら `Enabled` を `false` に戻して再起動します。既存のデータや鍵は保持してください。

## 認証時の確認事項

- アプリは設定した HTTPS の Origin と RP ID を照合し、端末での本人確認を要求します。親ドメインのワイルドカードは使用できません。
- 登録やログインの途中で別のログインやログアウトを行った場合は、最初からやり直してください。認証要求はブラウザー、利用者、操作の種類、有効期限に紐付き、一度だけ使用できます。
- テスト用の認証器による自動試験に加え、利用予定のブラウザーと端末で実際の公開 URL にアクセスして確認してください。

## 参考資料

- [Microsoft 公式 .NET 10 案内](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys/?view=aspnetcore-10.0)
- [対象版 SignInManager](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Identity/Core/src/SignInManager.cs)
- [対象版 EF store](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Identity/EntityFrameworkCore/src/UserStore.cs)
