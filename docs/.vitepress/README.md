# Pages の管理

本文の正本は `docs/*.md` と `docs/images/`。`.vitepress/site/` はビルド時の生成物で、直接編集・コミットしない。

- `npm ci`：固定したVitePress依存の導入
- `npm run docs:check`：DesignReferenceの固定資産・製品アイコン・文書リンクを検査
- `npm run docs:build`：検査、正本からのソース生成、VitePressビルド
- `npm run docs:dev`：正本から生成してプレビュー用サーバーを起動
- `npm run docs:preview`：ビルド済みサイトをプレビュー

出力は `.vitepress/dist/`。GitHub Pagesは社内限定とし、workflowは配信前後にREST APIの `public=false` を確認する。設定できていない場合は配信を停止する。

テーマ・書体・アイコン・サイト識別はDesignReferenceが正本。更新はレビュー済みの完全コミットSHAを指定して行う。

```sh
node scripts/pages-sync-reference.mjs --source /path/to/DesignReference --commit <40桁SHA>
npm run docs:build
```

`reference/SOURCE.json` に固定コミットとファイルハッシュを記録する。実接続設定、SAML応答、Cookie、秘密鍵、実ユーザーデータはサイトや出典台帳へ含めない。
