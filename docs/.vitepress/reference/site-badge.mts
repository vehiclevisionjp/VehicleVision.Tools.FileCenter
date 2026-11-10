// 社内向け(公開していない)Pages の見分け用に、左上の「みみ」と、同じ色のファビコンを付ける。
// 色はリポジトリ名から決まる(同じ名前なら、いつも同じ色)。公開している Pages には、このファイルを入れない。
// 使い方(VitePress の config.mts):  head: [...siteBadge(), ...]   (ファビコンの link は、ここで置き換わるので別に書かない)
//       (Vite のアプリ。みみは付けず、ファビコンだけ):  plugins: [siteFavicon()]   (index.html の <link rel="icon"> が置き換わる)
// 切り替え: 環境変数 VV_SITE_BADGE=off で付けない。VV_SITE_BADGE_REPO で、名前を決め打ちできる(色の確認用)。
import { createHash } from "node:crypto"
import { execSync } from "node:child_process"
import path from "node:path"

// VitePress の HeadConfig と同じ形(vitepress が無いリポジトリ=Vite のアプリでも使えるよう、ここで定義する)
type Head = [string, Record<string, string>] | [string, Record<string, string>, string]

// リポジトリ名(owner を除く)。Actions では GITHUB_REPOSITORY、手元では origin の URL、無ければフォルダ名
function repoName(): string {
  const fromEnv = process.env.VV_SITE_BADGE_REPO || process.env.GITHUB_REPOSITORY
  if (fromEnv) return fromEnv.split("/").pop()!
  try {
    const url = execSync("git remote get-url origin", { stdio: ["ignore", "pipe", "ignore"] }).toString().trim()
    return url.replace(/\.git$/, "").split(/[/:]/).pop()!
  } catch {
    return path.basename(process.cwd())
  }
}

// リポジトリ名の SHA-256 の先頭 4 バイトを 0〜359 に畳んで、色相にする(例外の表は持たない)
function hue(name: string): number {
  return createHash("sha256").update(name).digest().readUInt32BE(0) % 360
}

export function siteColor(name = repoName()) {
  const h = hue(name)
  // 白字・白背景・暗色背景のどれの上でも見分けられる明るさ(彩度は固定)
  return { name, hue: h, light: `hsl(${h} 72% 38%)`, dark: `hsl(${h} 78% 58%)` }
}

// ファビコン(サイトの色の角丸の四角に、白い「V」)
function faviconHref(light: string): string {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="7" fill="${light}"/><path d="M7 9l9 15 9-15h-5l-4 7-4-7z" fill="#fff"/></svg>`
  return `data:image/svg+xml,${encodeURIComponent(svg)}`
}

// Vite のアプリ用(ファビコンだけ)。index.html の <link rel="icon" ...> を、サイトの色のものに置き換える。apple-touch-icon は残す
export function siteFavicon() {
  return {
    name: "vv-site-favicon",
    transformIndexHtml(html: string): string {
      if (process.env.VV_SITE_BADGE === "off") return html
      const link = `<link rel="icon" type="image/svg+xml" href="${faviconHref(siteColor().light)}" />`
      const rest = html.replace(/[ \t]*<link\s+rel="icon"[^>]*>[ \t]*\r?\n?/g, "")
      return rest.replace(/<\/head>/, `    ${link}\n  </head>`)
    },
  }
}

const SIZE = 48   // みみの大きさ(px)

export function siteBadge(): Head[] {
  if (process.env.VV_SITE_BADGE === "off") return []
  const c = siteColor()
  const css =
    `:root{--vv-site-color:${c.light}}` +
    `:root.dark,:root[data-theme="dark"]{--vv-site-color:${c.dark}}` +
    // 画面の左上に固定した、斜めに切った三角形。クリックは下に通す。印刷には出さない
    `body::before{content:"";position:fixed;top:0;left:0;width:0;height:0;border-top:${SIZE}px solid var(--vv-site-color);border-right:${SIZE}px solid transparent;z-index:100;pointer-events:none}` +
    `@media print{body::before{display:none}}` +
    // ロゴがみみに重ならないよう、タイトルを少し右へ
    `.VPNavBarTitle .title{padding-left:12px}`
  return [
    ["link", { rel: "icon", type: "image/svg+xml", href: faviconHref(c.light) }],
    ["meta", { name: "vv-site-color", content: `${c.name} ${c.light}` }],
    ["style", {}, css],
  ]
}
