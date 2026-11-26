/* global document, getComputedStyle, innerWidth, innerHeight, devicePixelRatio */
import assert from 'node:assert/strict';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { chromium } from '@playwright/test';

const [baseUrl, runtimeRoot, output] = process.argv.slice(2);
const credentials = JSON.parse(
  (
    await readFile(
      join(
        runtimeRoot,
        'Local/App_VehicleVision.Internal.FileCenter/Config/Identity/InitialAdministrator.json',
      ),
      'utf8',
    )
  ).replace(/^\uFEFF/, ''),
);
await mkdir(output, { recursive: true });
const browser = await chromium.launch();
try {
  const page = await browser.newPage({
    viewport: { width: 1440, height: 900 },
    deviceScaleFactor: 1,
    timezoneId: 'Asia/Tokyo',
  });
  await page.goto(new URL('/Account/Login', baseUrl).href);
  await page.locator('#UserName').fill(credentials.UserName);
  await page.locator('#Password').fill(credentials.Password);
  await page.getByRole('button', { name: 'ログイン', exact: true }).click();
  await page.waitForURL('**/Explorer');

  async function token() {
    return page
      .locator('input[name="__RequestVerificationToken"]')
      .first()
      .getAttribute('value');
  }

  const site = await page.request.post(
    new URL('/Explorer/CreateSite', baseUrl).href,
    {
      form: {
        name: 'UIレビュー用サイト',
        allowFolderCreation: 'true',
        __RequestVerificationToken: await token(),
      },
    },
  );
  assert.equal(site.status(), 200);
  assert.match(site.url(), /\/Explorer\/Site\/[0-9a-f-]+$/);
  await page.goto(site.url());
  const empty = await page.locator('.drive-empty').innerText();

  const id = new URL(site.url()).pathname.split('/').at(-1);
  const upload = await page.request.post(
    new URL('/Explorer/Upload/' + id, baseUrl).href,
    {
      multipart: {
        __RequestVerificationToken: await token(),
        files: {
          name: 'sample-document.txt',
          mimeType: 'text/plain',
          buffer: Buffer.from('Synthetic file for the UI comparison.'),
        },
      },
    },
  );
  assert.equal(upload.status(), 200);
  await page.goto(site.url());
  await page.getByText('sample-document.txt', { exact: true }).waitFor();

  const selectors = {
    root: 'html',
    heading: '.drive-heading h1',
    body: 'body',
    navigation: '.app-nav-links a',
    sidebar: '.drive-sidebar > a',
    tableHeading: '.vv-table thead th:nth-child(2)',
    tableCell: '.vv-table tbody td:nth-child(2)',
    button: '.vv-toolbar .uk-button',
    headingButton: '.drive-heading .uk-button',
    searchButton: '.drive-search .uk-button',
    header: '.vv-app-header',
    toolbar: '.vv-toolbar',
  };
  const tokens = [
    '--fs-xs',
    '--fs-sm',
    '--fs-md',
    '--fs-lg',
    '--fs-xl',
    '--fs-2xl',
    '--leading-body',
    '--leading-heading',
    '--leading-control',
    '--font-body',
    '--font-heading',
    '--color-bg',
    '--color-surface',
    '--color-text',
    '--color-border',
  ];

  async function measure() {
    return page.evaluate(
      ({ selectors, tokens }) => {
        const rootStyle = getComputedStyle(document.documentElement);
        const styles = Object.fromEntries(
          Object.entries(selectors).map(([name, selector]) => {
            const element = document.querySelector(selector);
            if (!element) return [name, null];
            const style = getComputedStyle(element);
            return [
              name,
              {
                selector,
                fontSize: style.fontSize,
                lineHeight: style.lineHeight,
                color: style.color,
                background: style.backgroundColor,
              },
            ];
          }),
        );
        const toolbar = document.querySelector('.vv-toolbar');
        const table = document.querySelector('.drive-table-scroll');
        const buttons = Array.from(toolbar.querySelectorAll('button'));
        return {
          viewport: {
            width: innerWidth,
            height: innerHeight,
            devicePixelRatio,
          },
          theme: document.documentElement.dataset.theme,
          documentScrollWidth: document.documentElement.scrollWidth,
          toolbarRows: new Set(
            buttons.map((button) =>
              Math.round(button.getBoundingClientRect().top),
            ),
          ).size,
          navigationToggleVisible: Boolean(
            document.querySelector('[data-nav-toggle]').getClientRects().length,
          ),
          tableWidth: { client: table.clientWidth, scroll: table.scrollWidth },
          tokens: Object.fromEntries(
            tokens.map((name) => [
              name,
              rootStyle.getPropertyValue(name).trim(),
            ]),
          ),
          styles,
        };
      },
      { selectors, tokens },
    );
  }

  function verifyTypography(measurement) {
    const expected = {
      heading: ['28px', '39.2px'],
      navigation: ['14px', '23.8px'],
      sidebar: ['14px', '23.8px'],
      tableHeading: ['14px', '23.8px'],
      tableCell: ['14px', '23.8px'],
      button: ['14px', '16.8px'],
      headingButton: ['14px', '16.8px'],
      searchButton: ['14px', '16.8px'],
    };
    for (const [name, typography] of Object.entries(expected)) {
      const { fontSize, lineHeight } = measurement.styles[name];
      assert.deepEqual([fontSize, lineHeight], typography, name);
    }
  }

  const comparison = {};
  for (const theme of ['light', 'dark']) {
    await page
      .locator('[data-theme-set="' + theme + '"]')
      .evaluate((button) => button.click());
    await page.waitForFunction(
      (theme) => document.documentElement.dataset.theme === theme,
      theme,
    );
    await page.evaluate(() => document.fonts.ready);
    comparison[theme] = await measure();
    verifyTypography(comparison[theme]);
    assert.equal(comparison[theme].theme, theme);
    assert.deepEqual(comparison[theme].viewport, {
      width: 1440,
      height: 900,
      devicePixelRatio: 1,
    });
    await page.screenshot({
      path: join(output, theme + '.png'),
      animations: 'disabled',
    });
  }

  await page.setViewportSize({ width: 720, height: 450 });
  const reflow = await measure();
  verifyTypography(reflow);
  await page.setViewportSize({ width: 1440, height: 900 });
  const missing = await page.goto(
    new URL('/not-registered-for-review', baseUrl).href,
  );
  assert.equal(missing.status(), 404);
  assert.equal(
    await page.locator('.vv-state-title').innerText(),
    'ページが見つかりません',
  );
  const error = await page.locator('.vv-state').innerText();

  await writeFile(
    join(output, 'styles.json'),
    JSON.stringify(
      {
        environment:
          'GitHub Actions Windows Chromium, isolated managed host / synthetic local sign-in',
        screen: '共有エクスプローラー / UIレビュー用サイト',
        comparison,
        reflow,
        empty,
        error,
      },
      null,
      2,
    ),
  );
} finally {
  await browser.close();
}
