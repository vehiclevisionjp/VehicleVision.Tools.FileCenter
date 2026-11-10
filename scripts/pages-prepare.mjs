import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const docs = path.join(root, 'docs')
const output = path.join(docs, '.vitepress/site')
const reference = path.join(docs, '.vitepress/reference')
const github = 'https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter/blob/master/'

// Only this generated directory is replaced. Authoritative Markdown remains docs/*.md.
if (path.relative(root, output) !== path.join('docs', '.vitepress', 'site')) throw Error('生成先が想定した作業領域外です。')
if (fs.existsSync(output) && fs.lstatSync(output).isSymbolicLink()) throw Error('生成先をリンクにできません。')
fs.rmSync(output, { recursive: true, force: true })
fs.mkdirSync(output, { recursive: true })

function rewriteLink(href) {
  if (/^[a-z][a-z0-9+.-]*:|^#|^\/\//i.test(href)) return href
  const [pathname, fragment] = href.split('#', 2)
  const suffix = fragment === undefined ? '' : `#${fragment}`
  if (pathname === '../README.md') return `${github}README.md${suffix}`
  if (pathname === '../LICENSE' || pathname === '../NOTICE') return `${github}${pathname.slice(3)}${suffix}`
  if (pathname.startsWith('upstream/')) return `${github}docs/${pathname}${suffix}`
  if (pathname === 'README.md' || pathname === './README.md') return `index.md${suffix}`
  return href
}

for (const name of fs.readdirSync(docs).filter(name => name.endsWith('.md'))) {
  const content = fs.readFileSync(path.join(docs, name), 'utf8').replaceAll('\r\n', '\n')
    .replace(/\]\(([^)]+)\)/g, (_, href) => `](${rewriteLink(href)})`)
  fs.writeFileSync(path.join(output, name === 'README.md' ? 'index.md' : name), content)
}
fs.cpSync(path.join(docs, 'images'), path.join(output, 'images'), { recursive: true })
fs.cpSync(path.join(reference, 'public'), path.join(output, 'public'), { recursive: true })
console.log('docs/*.mdを正本としてPages用ソースを生成しました。')
