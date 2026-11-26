import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const lock = JSON.parse(fs.readFileSync(path.join(root, 'vcommon.lock.json'), 'utf8'));
if (lock.repository !== 'vehiclevisionjp/VehicleVision.Internal.vCommon' || !/^[0-9a-f]{40}$/.test(lock.commit)) throw Error('Invalid vCommon pin');
const designToolsCommit = lock.designToolsCommit ?? lock.commit;
if (!/^[0-9a-f]{40}$/.test(designToolsCommit)) throw Error('Invalid vCommon design tools pin');
const hash = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
const lf = bytes => Buffer.from(bytes.toString('utf8').replaceAll('\r\n', '\n'));
const safe = (base, relative) => {
  if (relative.split('/').some(part => !part || part === '.' || part === '..') || /[\\:]/.test(relative)) throw Error('Invalid shared source path');
  const target = path.join(base, ...relative.split('/'));
  if (fs.lstatSync(target).isSymbolicLink()) throw Error('Shared source must be a real file');
  return target;
};
const auth = path.join(root, 'external/Authentication');
const authSource = JSON.parse(fs.readFileSync(path.join(auth, '.vcommon-source.json'), 'utf8'));
if (authSource.repository !== lock.repository || authSource.commit !== lock.commit || authSource.module !== 'authentication') throw Error('Authentication source pin differs');
for (const file of authSource.files) {
  const bytes = fs.readFileSync(safe(auth, file.path));
  if (hash(file.text ? lf(bytes) : bytes) !== file.sha256) throw Error(`Shared authentication drift: ${file.path}`);
}
const tools = path.join(root, 'external/DesignTools');
const toolsSource = JSON.parse(fs.readFileSync(path.join(tools, 'SOURCE.json'), 'utf8'));
if (toolsSource.repository !== lock.repository || toolsSource.commit !== designToolsCommit) throw Error('Design tool pin differs');
for (const file of toolsSource.files) if (hash(lf(fs.readFileSync(safe(tools, file.file)))) !== file.sha256) throw Error(`Shared design tool drift: ${file.file}`);
const reference = JSON.parse(fs.readFileSync(path.join(tools, 'design/reference.json'), 'utf8'));
if (reference.repository !== lock.designRepository || reference.commit !== lock.designCommit || reference.framework.version !== lock.uikitVersion) throw Error('DesignReference source pin differs');
const frontend = JSON.parse(fs.readFileSync(path.join(root, 'src/VehicleVision.Internal.vFileCenter/Frontend/package.json'), 'utf8'));
if (frontend.dependencies.uikit !== lock.uikitVersion) throw Error('UIkit differs from the common fixed version');
const www = path.join(root, 'src/VehicleVision.Internal.vFileCenter/wwwroot');
const product = JSON.parse(fs.readFileSync(path.join(www, 'product-icon-source.json'), 'utf8'));
if (product.repository !== lock.designRepository || product.commit !== lock.productDesignCommit || product.product !== 'Internal.vFileCenter') throw Error('Product icon source pin differs');
for (const file of product.files) {
  const bytes = fs.readFileSync(safe(www, file.target));
  if (hash(file.text ? lf(bytes) : bytes) !== file.sha256) throw Error(`Product icon drift: ${file.target}`);
}
execFileSync(process.execPath, [path.join(tools, 'scripts/design-sync.mjs'), '--target', path.join(root, 'src/VehicleVision.Internal.vFileCenter/wwwroot/design-reference'), '--check'], { stdio: 'inherit' });
console.log(`vFileCenter shared sources: vCommon ${lock.commit.slice(0, 7)}, DesignReference ${lock.designCommit.slice(0, 7)}`);
