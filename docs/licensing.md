# 著作権とライセンス

[ドキュメント一覧](README.md)

このリポジトリのベースはMITではなくApache-2.0です。ルートの[LICENSE](../LICENSE)を変更せず維持し、追加・改変部分にもApache-2.0を適用します。

元のコードの著作権はIPA CyberLab・Daiyuu Nobori氏・SoftEther VPN Project等の元の権利者に残ります。各ソースの既存表示を維持しています。Forkやアプリ名・ロゴの変更によって著作権が移転するわけではありません。

PMCによる追加・改変部分の表示は次で統一します。元のコード全体の権利を主張する表示ではありません。

```text
Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
```

日本語表記は「株式会社ピー・エム・シー ITソリューション事業部」です。出典と改変の概要は[NOTICE](../NOTICE)に記載し、改変したC#・Razorソースにも変更表示を付けています。今後、上流由来のファイルを変更するときも元の表示を保持し、変更表示を維持・追加してください。

## 配布時

- アプリのビルド・publish出力には、`LICENSE`、`NOTICE`、`licenses/IPA-DN-Cores-LICENSE.txt`を自動同梱します。CIでも存在と原本との一致を確認します。
- ソースを配布するときは、各ファイルの既存の権利表示・変更表示も維持してください。
- UIkit・Prismのライセンスは`wwwroot/dist/licenses/`、バンドル内のライセンスコメントは`wwwroot/dist/js/site.js.LEGAL.txt`に含みます。第三者のライセンスはPMCの表示で置き換えません。その他の依存パッケージにも、それぞれの利用条件が適用されます。
- フッターにはPMCの改変部分の表示、上流の出典・著作権、ライセンス情報へのリンクを表示します。元の作者によるPMC版への承認・推奨を意味しません。

根拠は[Apache License 2.0 第4条](https://www.apache.org/licenses/LICENSE-2.0#redistribution)です。
