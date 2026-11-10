import fs from 'node:fs'
import path from 'node:path'
import crypto from 'node:crypto'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const reference = path.join(root, 'docs/.vitepress/reference')
const source = JSON.parse(fs.readFileSync(path.join(reference, 'SOURCE.json'), 'utf8'))
if (source.repository !== 'vehiclevisionjp/VehicleVision.DesignReference' || !/^[0-9a-f]{40}$/.test(source.commit)) throw Error('DesignReference出典が不正です。')
for (const file of source.files) {
  if (path.isAbsolute(file.target) || file.target.split(/[\\/]/).includes('..')) throw Error('出典台帳のパスが不正です。')
  const data = fs.readFileSync(path.join(reference, file.target))
  const bytes = file.text ? Buffer.from(data.toString('utf8').replaceAll('\r\n', '\n')) : data
  if (crypto.createHash('sha256').update(bytes).digest('hex') !== file.sha256) throw Error(`DesignReference資産が不一致: ${file.target}`)
}
for (const file of source.generatedFiles ?? []) {
  if (path.basename(file.target) !== file.target) throw Error('生成資産のパスが不正です。')
  const bytes = Buffer.from(fs.readFileSync(path.join(reference, file.target), 'utf8').replaceAll('\r\n', '\n'))
  if (crypto.createHash('sha256').update(bytes).digest('hex') !== file.sha256) throw Error(`生成資産が不一致: ${file.target}`)
}
for (const required of ['public/icons/vfilecenter/favicon.svg', 'public/icons/vfilecenter/icon-180.png']) {
  if (!source.files.some(file => file.target === required)) throw Error(`製品固有アイコンが未登録: ${required}`)
}
const docs = path.join(root, 'docs')
let links = 0
for (const name of fs.readdirSync(docs).filter(name => name.endsWith('.md'))) {
  const body = fs.readFileSync(path.join(docs, name), 'utf8').replace(/```[\s\S]*?```/g, '')
  for (const match of body.matchAll(/\]\(([^)]+)\)/g)) {
    const href = match[1]
    if (/^[a-z][a-z0-9+.-]*:|^#|^\/\//i.test(href)) continue
    const relative = decodeURIComponent(href.split('#')[0])
    const target = path.resolve(docs, relative)
    if (!target.startsWith(`${root}${path.sep}`) || !fs.existsSync(target)) throw Error(`文書リンクが存在しません: ${name}: ${href}`)
    links++
  }
}
console.log(`Pages: ${source.files.length}固定資産と${links}ローカル文書リンクを確認しました。`)
