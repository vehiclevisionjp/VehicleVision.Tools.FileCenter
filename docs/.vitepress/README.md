# Pages の管理

公開対象は `scripts/pages-prepare.mjs` の guides に列挙した Markdown のみ。過去の検証記録や画面画像は配信しない。`.vitepress/site/` はビルド時の生成物で、直接編集・コミットしない。

- `npm ci`：固定したVitePress依存の導入
- `npm run docs:check`：DesignReferenceの固定資産・製品アイコン・文書リンクを検査
- `npm run docs:build`：検査、正本からのソース生成、VitePressビルド
- `npm run docs:dev`：正本から生成してプレビュー用サーバーを起動
- `npm run docs:preview`：ビルド済みサイトをプレビュー

出力は `.vitepress/dist/`。公開対象を `scripts/pages-prepare.mjs` で指定し、master から公開用 GitHub Pages に配信します。

テーマ・書体・アイコン・サイト識別はDesignReferenceが正本。更新はレビュー済みの完全コミットSHAを指定して行う。

```sh
node scripts/pages-sync-reference.mjs --source /path/to/DesignReference --commit <40桁SHA>
npm run docs:build
```

`reference/SOURCE.json` に固定コミットとファイルハッシュを記録する。実接続設定、SAML応答、Cookie、秘密鍵、実ユーザーデータはサイトや出典台帳へ含めない。
