import fs from 'node:fs'
import path from 'node:path'
import crypto from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const args = process.argv.slice(2)
const option = name => { const i = args.indexOf(name); return i < 0 ? undefined : args[i + 1] }
const source = option('--source')
const commit = option('--commit')
if (!source || !/^[0-9a-f]{40}$/.test(commit ?? '')) throw Error('使い方: node scripts/pages-sync-reference.mjs --source <DesignReference> --commit <40桁SHA>')
const sourceRoot = path.resolve(source)
const git = (...gitArgs) => execFileSync('git', ['-c', `safe.directory=${sourceRoot}`, '-C', sourceRoot, ...gitArgs], { maxBuffer: 64 * 1024 * 1024 })
git('cat-file', '-e', `${commit}^{commit}`)

const files = [
  ['tokens/export/vitepress-theme.css', 'theme.css', true],
  ['docs/.vitepress/site-badge.mts', 'site-badge.mts', true],
  ...['ZenKakuGothicNew-Regular.woff2', 'ZenKakuGothicNew-Bold.woff2', 'ZenMaruGothic-Bold.woff2', 'MyricaM.woff2'].map(name => [`fonts/${name}`, `public/fonts/${name}`, false]),
  ...['ZenKakuGothicNew-OFL.txt', 'ZenMaruGothic-OFL.txt', 'Myrica-LICENSE_M+.txt', 'Myrica-LICENSE_OFL.txt'].map(name => [`fonts/licenses/${name}`, `public/fonts/licenses/${name}`, true]),
  ['assets/icons/products/Internal.vFileCenter/favicon.svg', 'public/icons/vfilecenter/favicon.svg', true],
  ['assets/icons/products/Internal.vFileCenter/favicon.ico', 'public/icons/vfilecenter/favicon.ico', false],
  ['assets/icons/products/Internal.vFileCenter/biikurun-icon-180.png', 'public/icons/vfilecenter/icon-180.png', false]
]
const prepared = files.map(([from, target, text]) => {
  const blob = git('show', `${commit}:${from}`)
  const bytes = text ? Buffer.from(blob.toString('utf8').replaceAll('\r\n', '\n')) : blob
  return { from, target, text, bytes }
})
const output = path.join(root, 'docs/.vitepress/reference')
for (const file of prepared) {
  const target = path.join(output, file.target)
  fs.mkdirSync(path.dirname(target), { recursive: true })
  fs.writeFileSync(target, file.bytes)
}
const css = `@font-face { font-family: 'Zen Kaku Gothic New'; font-style: normal; font-weight: 400; font-display: swap; src: url('/fonts/ZenKakuGothicNew-Regular.woff2') format('woff2'); }
@font-face { font-family: 'Zen Kaku Gothic New'; font-style: normal; font-weight: 700; font-display: swap; src: url('/fonts/ZenKakuGothicNew-Bold.woff2') format('woff2'); }
@font-face { font-family: 'Zen Maru Gothic'; font-style: normal; font-weight: 700; font-display: swap; src: url('/fonts/ZenMaruGothic-Bold.woff2') format('woff2'); }
@font-face { font-family: 'Myrica M'; font-style: normal; font-weight: 400; font-display: swap; src: url('/fonts/MyricaM.woff2') format('woff2'); }
`
fs.writeFileSync(path.join(output, 'fonts.css'), css)
const generatedFiles = [{ target: 'fonts.css', sha256: crypto.createHash('sha256').update(css).digest('hex') }]
fs.writeFileSync(path.join(output, 'SOURCE.json'), `${JSON.stringify({
  repository: 'vehiclevisionjp/VehicleVision.DesignReference', commit,
  files: prepared.map(file => ({ source: file.from, target: file.target, text: file.text, sha256: crypto.createHash('sha256').update(file.bytes).digest('hex') })),
  generatedFiles,
  note: '同期は固定コミットのGit blobから行う。作業ツリーやmainの内容を直接コピーしない。'
}, null, 2)}\n`)
console.log(`DesignReference ${commit.slice(0, 7)}: ${prepared.length} Pages資産を同期しました。`)
