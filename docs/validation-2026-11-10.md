# 2026-11-10の改名・共通化の検証

対象は`feature/rename-vfilecenter-common`。本番配備先はAzure PaaS（App Service前提）。この変更でAzure資源の作成・本番配備は行っていない。

## 確認したもの

| 対象 | 結果 |
| --- | --- |
| 改名後Releaseビルド | 成功。namespace/project/solution/DLLをvFileCenterへ統一 |
| 永続識別子 | RuntimeApplicationId、旧Local/App領域、Data Protection用途、単一起動キー、Cookie・Redis prefixを保持。保護済みペイロードの互換テスト成功 |
| vCommon認証 | `1616e21d6bcf63930e73a8c1554d3873f22ace54`を固定取り込み、出典・ハッシュ検査成功 |
| Linux .NET回帰 | Dockerのverification stageでCores27件、アプリ60件成功。SQL Server/Redis/Blobの実接続環境未指定9件はskip |
| ID/PASS制限 | 許可外POSTが照合前に拒否されること、TOTP/回復コード継続、旧local Cookieの拠点外解除、SAML/ゲスト独立を合成環境で確認。2分進めたCookieでSecurityStamp更新後の方式/MFA保持と失効も検証 |
| 転送信頼境界 | 明示proxyのみ、偽XFF・偽チェーン・不正・未設定・RemoteIp不明を検証。ホスト自動forwardingの広い設定も既定optionsで無効にすること、2段の既知proxy途中で止まった要求も拒否することを確認 |
| フロント | Lint、Prettier、TypeScript、生成資産、UI回帰13件成功 |
| 共通デザイン | DesignReference固定版の55資産、Zen系/Myrica、Google Icons、UIkit3.25.29を同梱・検査。製品vFアイコンは別途固定出典を記録 |
| Linux QAイメージ | 固定SDK/runtime digestでビルド成功。Cores起動に必要な公開sample PKI fixtureを保持し、実環境PFX/鍵・Localデータはcontext除外 |
| 合成HTTP回帰 | 最終publish成果物で、共通ヘッダー・テーマ上部導線・固定CSS/JS/製品アイコン配信と、ゲスト送受信、暗号化/ZIP、削除CSRF、共有/権限/CSV、PIN、Webホストのsmoke61項目成功 |
| ドキュメントサイト | VitePressと固定DesignReference資産、本文生成・リンク検査を実装。private Pagesの実配信は親の変更適用工程で別途確認 |

最初のWindows実行ではローカルのアプリ制御ポリシーによりCores DLLの実行が拒否された。その保護を変更せず、Linux QAで回帰を完了した。

## 画面と画像

Chrome上で共通色・書体・Google Icons適用後の送信画面を確認し、段階証跡`images/01-send.jpg`を取得した。その後のファイル選択/画面操作はブラウザ連携の安全確認で停止した。横断レビューに沿って鉄紺ヘッダー・製品識別・テーマ上部導線を追加したため、この段階画像は最終画面ではない。最終ヘッダー、モバイル・ダーク等の実画面確認は未完了。

旧配色のスクリーンショットを現行画面として案内しないよう、操作ガイドの古い図の参照を外した。未確認を成功扱いにせず、画像更新と画面受入を次の確認項目に残す。合成QAのcontainer/networkと生成された認証情報を含むruntime領域は撤去済み。

## Azure導入前に残るもの

- App Serviceの対象、OS/runtime、plan/費用、公開OriginとGWS Entity ID/ACS、割り当てるRBACの確定。
- 既存HOME/data/FileCenter・DB/Blob・Redis・Data Protection鍵/証明書・Key Vault参照の照合。
- PaaS入口の実際の接続元・信頼proxy・HTTPS転送、承認済み拠点CIDR、GWS実テナントでの受入。
- Azure側WAF・大容量アップロード/ZIP/ゲスト・PIN経路の導入条件、バックアップからの復元、切り戻し。
- 共通デザインのダーク/モバイル/200%拡大・キーボード等の実画面受入。

コード・ローカルQAの成功を、Azure実機・本番確認の完了とは扱わない。

## ログイン方式の共通タブ追加

基準は統合済みmaster `c1f48087`。vCommon `a1d1b3116b952e5a029776e21eaf82567448230c`、DesignReference `159858dcdb8089334e4ede295537ab5c441cd212`の57資産へ更新し、共通の`app-login-tabs.css/js`を採用した。controller/model/認証backend・共有認証コードに変更はない。

- Linux publishとCores27件・アプリ60件が成功。外部接続先未指定9件はskip。
- publish成果物でSSO/IDPASS両方・IDPASSのみ・SSOのみ・双方不可の4状態を確認。CSRF、拠点外からの直接POST拒否、入力エラー時のlocal選択・ユーザーIDとreturn URL保持・パスワードの非再表示が成功。
- 実際のRazor応答6件をJSDOMへ読み込み、非JSでの利用可能panelの可視性、単一方式の非タブ化、初期SSO/エラー後local、ARIAの関連付け、Home/End・クリックでの切替、入力DOMと値の保持、切替時に認証送信しないことを確認。
- 既存のゲスト送受信・共有・ZIP・暗号化・CSRF・PIN等のHTTP smoke63項目が成功。

この局所DOM/HTTP確認はpixel確認ではない。過去のCUA停止境界を維持し、vFileCenter実画面での再試行や画像取得はしていない。Azure実機・実GWSテナントでの受入も本変更では行っていない。合成runtimeと認証情報を含む試験領域は確認後に撤去済み。
