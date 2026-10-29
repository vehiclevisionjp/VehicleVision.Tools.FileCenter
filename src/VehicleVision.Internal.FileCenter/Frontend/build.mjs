import { build } from 'esbuild';
import * as sass from 'sass';
import { cp, mkdir, writeFile, watch } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('.', import.meta.url));
const output = new URL('../wwwroot/dist/', import.meta.url);
async function compile() {
  await mkdir(new URL('css/', output), { recursive: true });
  await build({
    absWorkingDir: root,
    entryPoints: ['src/site.ts'],
    outfile: fileURLToPath(new URL('js/site.js', output)),
    bundle: true,
    format: 'iife',
    target: ['es2022'],
    minify: true,
    legalComments: 'linked',
  });
  const css = sass.compile(
    fileURLToPath(new URL('src/styles/site.scss', import.meta.url)),
    {
      loadPaths: [fileURLToPath(new URL('node_modules/', import.meta.url))],
      style: 'compressed',
      // UIkit 3 uses legacy Sass imports internally.
      quietDeps: true,
      silenceDeprecations: ['import'],
    },
  );
  await writeFile(new URL('css/site.css', output), css.css);
  for (const [name, source] of Object.entries({
    'uikit.txt': 'uikit/LICENSE.md',
    'prism.txt': 'prismjs/LICENSE',
  })) {
    await mkdir(new URL('licenses/', output), { recursive: true });
    await cp(
      new URL(`node_modules/${source}`, import.meta.url),
      new URL(`licenses/${name}`, output),
    );
  }
  console.log('Built wwwroot/dist (TypeScript, SCSS and licenses).');
}
await compile();
if (process.argv.includes('--watch')) {
  console.log('Watching Frontend/src; run npm run check for type checking.');
  // Serial builds avoid partially overlapping writes during rapid edits.
  for await (const event of watch(new URL('src/', import.meta.url), {
    recursive: true,
  })) {
    if (event.filename) {
      try {
        await compile();
      } catch (error) {
        console.error(error);
      }
    }
  }
}
