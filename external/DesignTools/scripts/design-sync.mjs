import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const ownRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const defaultReference = path.join(ownRoot, 'design/reference.json');
const utf8 = bytes => bytes.toString('utf8').replace(/^\uFEFF/, '').replaceAll('\r\n', '\n');
const digest = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
const textDigest = bytes => digest(Buffer.from(utf8(bytes)));
const json = file => JSON.parse(utf8(fs.readFileSync(file)));
const run = (command, args, options = {}) => execFileSync(command, args, { stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 32 * 1024 * 1024, ...options });
const git = (repo, ...args) => run('git', ['-c', `safe.directory=${path.resolve(repo).replaceAll('\\', '/')}`, '-C', repo, ...args]);

function relativeFile(value) {
  if (typeof value !== 'string' || !value || value.includes('\\') || path.posix.isAbsolute(value) || value.split('/').some(p => !p || p === '.' || p === '..')) {
    throw new Error(`管理資産の相対パスが不正: ${value}`);
  }
  return value;
}

function under(root, relative) {
  relativeFile(relative);
  const result = path.resolve(root, ...relative.split('/'));
  if (!result.startsWith(`${path.resolve(root)}${path.sep}`)) throw new Error('対象ディレクトリの外へ書き込めません');
  let current = path.resolve(root);
  for (const part of relative.split('/')) {
    current = path.join(current, part);
    if (fs.existsSync(current) && fs.lstatSync(current).isSymbolicLink()) throw new Error(`リンクを経由した資産更新はできません: ${current}`);
  }
  return result;
}

function withoutLinks(absolute) {
  const resolved = path.resolve(absolute);
  let cursor = path.parse(resolved).root;
  for (const part of resolved.slice(cursor.length).split(path.sep).filter(Boolean)) {
    cursor = path.join(cursor, part);
    if (fs.existsSync(cursor) && fs.lstatSync(cursor).isSymbolicLink()) throw new Error(`複写先の親にもリンクを使えません: ${cursor}`);
  }
}

function removeTemporary(temp) {
  const root = path.resolve(os.tmpdir());
  const resolved = path.resolve(temp);
  if (path.dirname(resolved) !== root || !path.basename(resolved).startsWith('vv-design-') || fs.lstatSync(resolved).isSymbolicLink()) throw new Error('一時フォルダの削除範囲を確認できません');
  fs.rmSync(resolved, { recursive: true, force: true });
}

function reference(file) {
  const ref = json(file);
  if (ref.schemaVersion !== 1 || ref.repository !== 'vehiclevisionjp/VehicleVision.DesignReference' || !/^[a-f0-9]{40}$/.test(ref.commit) || !Array.isArray(ref.files) || !ref.files.length) throw new Error('DesignReferenceの固定元定義が不正');
  if (ref.theme !== 'explicit' || ref.framework?.name !== 'uikit' || !/^3\.[0-9]+\.[0-9]+$/.test(ref.framework.version) || ref.fontDelivery !== 'bundled') throw new Error('共通デザインの採用条件が不正');
  if (!/^[a-f0-9]{64}$/.test(ref.fontContract?.manifestSha256) || !/^[a-f0-9]{64}$/.test(ref.fontContract?.verifyScriptSha256)) throw new Error('書体の固定元定義が不正');
  const destinations = new Set();
  for (const file of ref.files) {
    relativeFile(file.source); relativeFile(file.destination);
    if (!/^[a-f0-9]{64}$/.test(file.sha256) || destinations.has(file.destination)) throw new Error('共通資産のハッシュまたは出力先が不正');
    destinations.add(file.destination);
  }
  return ref;
}

function listFiles(root, current = root) {
  return fs.readdirSync(current, { withFileTypes: true }).flatMap(entry => {
    if (entry.name === '.git') return [];
    const full = path.join(current, entry.name);
    if (entry.isSymbolicLink()) throw new Error('共通資産にリンクは含められません');
    return entry.isDirectory() ? listFiles(root, full) : [path.relative(root, full).split(path.sep).join('/')];
  });
}

function fileDigest(file) {
  const data = fs.readFileSync(file);
  return /\.(?:css|js|mjs|json|txt|md)$/i.test(file) ? textDigest(data) : digest(data);
}

export function checkDesign({ target, source: sourceRepo, referenceFile = defaultReference }) {
  const ref = reference(referenceFile);
  target = path.resolve(target);
  const marker = under(target, 'SOURCE.json');
  const source = json(marker);
  if (source.schemaVersion !== 1 || source.repository !== ref.repository || source.commit !== ref.commit || source.designReferenceVersion !== ref.designReferenceVersion || source.fontDelivery !== 'bundled' || source.theme !== 'explicit') throw new Error('アプリのDesignReference固定版がvCommonと異なります');
  if (JSON.stringify(source.framework) !== JSON.stringify(ref.framework)) throw new Error('UIkitの採用版がvCommonと異なります');
  for (const file of ref.files) {
    if (fileDigest(under(target, file.destination)) !== file.sha256) throw new Error(`共通デザイン資産が固定版と不一致: ${file.destination}`);
  }
  if (!Array.isArray(source.generated) || !source.generated.some(f => f.path === 'fonts/app/verify-fonts.mjs')) throw new Error('書体の検査情報がありません');
  for (const file of source.generated) {
    if (!/^[a-f0-9]{64}$/.test(file.sha256) || fileDigest(under(target, file.path)) !== file.sha256) throw new Error(`同梱資産が同期時と不一致: ${file.path}`);
  }
  const fonts = json(under(target, 'fonts/app/SOURCE.json'));
  if (fonts.commit !== ref.commit || fonts.source !== ref.repository || fonts.profile !== source.fonts.profile || fonts.withoutCode !== source.fonts.withoutCode || JSON.stringify(fonts.icons ?? []) !== JSON.stringify(source.fonts.icons)) throw new Error('書体の出典・採用条件が共通デザインと異なります');
  if (fonts.manifestSha256 !== ref.fontContract.manifestSha256 || textDigest(fs.readFileSync(under(target, 'fonts/app/manifest.json'))) !== ref.fontContract.manifestSha256 || textDigest(fs.readFileSync(under(target, 'fonts/app/verify-fonts.mjs'))) !== ref.fontContract.verifyScriptSha256) throw new Error('書体マニフェストまたは検査コードが固定版と異なります');
  run(process.execPath, [under(target, 'fonts/app/verify-fonts.mjs')]);
  if (sourceRepo) {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'vv-design-'));
    try {
      const expected = path.join(temp, 'expected');
      syncDesign({ source: sourceRepo, target: expected, ...source.fonts, referenceFile });
      const expectedSource = json(path.join(expected, 'SOURCE.json'));
      if (JSON.stringify(source.generated) !== JSON.stringify(expectedSource.generated)) throw new Error('生成資産のハッシュ台帳が固定元からの再生成結果と異なります');
    } finally { removeTemporary(temp); }
  }
  return { repository: ref.repository, commit: ref.commit, files: ref.files.length + source.generated.length, fonts: source.fonts };
}

export function syncDesign({ source, target, profile = 'recommended', withoutCode = false, icons = ['rounded'], referenceFile = defaultReference }) {
  const ref = reference(referenceFile);
  source = path.resolve(source); target = path.resolve(target);
  const compare = s => process.platform === 'win32' ? s.toLowerCase() : s;
  if (compare(source) === compare(target) || compare(source).startsWith(`${compare(target)}${path.sep}`) || compare(target).startsWith(`${compare(source)}${path.sep}`)) throw new Error('複写元と複写先を同じ作業ツリー内に置けません');
  if (!['recommended', 'minimum'].includes(profile) || !Array.isArray(icons) || icons.some(i => !['rounded', 'outlined', 'sharp'].includes(i)) || new Set(icons).size !== icons.length) throw new Error('書体・アイコンのプロファイルが不正');
  const resolved = utf8(git(source, 'rev-parse', '--verify', `${ref.commit}^{commit}`)).trim();
  if (resolved !== ref.commit) throw new Error('固定コミットを解決できません');
  for (const file of ref.files) {
    if (textDigest(git(source, 'show', `${ref.commit}:${file.source}`)) !== file.sha256) throw new Error(`固定元資産のハッシュ不一致: ${file.source}`);
  }
  if (fs.existsSync(target) && fs.lstatSync(target).isSymbolicLink()) throw new Error('複写先にリンクは使えません');
  withoutLinks(target);
  const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'vv-design-'));
  const snapshot = path.join(temp, 'reference');
  const stage = path.join(temp, 'output');
  try {
    run('git', ['-c', `safe.directory=${source.replaceAll('\\', '/')}`, 'clone', '--shared', '--no-checkout', '--no-hardlinks', source, snapshot]);
    git(snapshot, 'config', 'core.autocrlf', 'false');
    git(snapshot, 'sparse-checkout', 'init', '--no-cone');
    const paths = [...new Set([...ref.files.map(f => f.source), 'version.json', 'css/app-fonts.css', 'scripts/fonts/', 'fonts/app/', 'fonts/licenses/', ...icons.map(s => `fonts/MaterialSymbols${s[0].toUpperCase()}${s.slice(1)}.woff2`)])];
    git(snapshot, 'sparse-checkout', 'set', '--no-cone', '--', ...paths);
    git(snapshot, 'checkout', '--detach', ref.commit);
    fs.mkdirSync(stage);
    for (const file of ref.files) {
      const output = under(stage, file.destination);
      fs.mkdirSync(path.dirname(output), { recursive: true });
      fs.writeFileSync(output, Buffer.from(utf8(git(source, 'show', `${ref.commit}:${file.source}`))));
    }
    const options = [path.join(snapshot, 'scripts/fonts/sync-app-fonts.mjs'), stage, '--profile', profile];
    if (withoutCode) options.push('--without-code');
    if (icons.length) options.push('--with-icons', icons.join(','));
    run(process.execPath, options);
    const generated = listFiles(stage).filter(p => !ref.files.some(f => f.destination === p)).sort().map(p => ({ path: p, sha256: fileDigest(under(stage, p)) }));
    const marker = { schemaVersion: 1, repository: ref.repository, commit: ref.commit, designReferenceVersion: ref.designReferenceVersion, framework: ref.framework, theme: ref.theme, fontDelivery: ref.fontDelivery, fonts: { profile, withoutCode, icons }, files: ref.files, generated };
    fs.writeFileSync(path.join(stage, 'SOURCE.json'), `${JSON.stringify(marker, null, 2)}\n`);
    checkDesign({ target: stage, referenceFile });
    const staged = listFiles(stage);
    const oldMarker = path.join(target, 'SOURCE.json');
    const old = fs.existsSync(oldMarker) ? json(oldMarker) : null;
    if (old && old.repository !== ref.repository) throw new Error('既存SOURCE.jsonは別の資産を管理しています');
    for (const file of staged) under(target, file);
    const previous = [...(old?.files ?? []).map(f => f.destination), ...(old?.generated ?? []).map(f => f.path)];
    for (const file of previous) under(target, file);
    for (const file of staged) {
      const output = under(target, file);
      fs.mkdirSync(path.dirname(output), { recursive: true });
      fs.copyFileSync(under(stage, file), output);
    }
    for (const file of previous) if (!staged.includes(file) && fs.existsSync(under(target, file))) fs.unlinkSync(under(target, file));
    return checkDesign({ target, referenceFile });
  } finally {
    removeTemporary(temp);
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const value = option => { const i = args.indexOf(option); return i < 0 ? undefined : args[i + 1]; };
  try {
    const target = value('--target');
    if (!target) throw new Error('使い方: node scripts/design-sync.mjs --source <DesignReference> --target <専用静的資産フォルダ> [--profile recommended|minimum] [--without-code] [--icons rounded,outlined,sharp] [--check]');
    const options = { target, source: value('--source'), referenceFile: value('--reference') ?? defaultReference };
    const result = args.includes('--check') ? checkDesign(options) : syncDesign({ ...options, source: value('--source') ?? (() => { throw new Error('--sourceが必要です'); })(), profile: value('--profile') ?? 'recommended', withoutCode: args.includes('--without-code'), icons: value('--icons') === 'none' ? [] : (value('--icons') ?? 'rounded').split(',') });
    console.log(`DesignReference ${result.commit.slice(0, 7)}: ${result.files}資産の一致を確認`);
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
