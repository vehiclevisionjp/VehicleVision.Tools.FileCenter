/* global document, getComputedStyle, innerWidth */
// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
// Disposable localhost HTTPS application + Chromium virtual authenticator. Never targets production.
import { chromium } from '@playwright/test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
const publish = path.resolve(process.env.PASSKEY_QA_PUBLISH ?? '');
const cert = path.resolve(process.env.PASSKEY_QA_CERT ?? '');
assert.ok(publish.includes('TestResults') && cert.includes('TestResults'));
const output = path.join(publish, '..', 'passkey-browser');
const dataRoot = path.join(output, 'synthetic-runtime');
const config = path.join(
  dataRoot,
  'Local/App_VehicleVision.Internal.FileCenter/Config',
);
await mkdir(path.join(config, 'Identity'), { recursive: true });
await mkdir(path.join(config, 'AppSettings'), { recursive: true });
await mkdir(path.join(config, 'FileCenter'), { recursive: true });
await writeFile(path.join(publish, 'approot'), '');
const origin = 'https://localhost:5443';
const password = 'Synthetic-local-only!123';
const json = async (file, value) =>
  writeFile(path.join(config, file), JSON.stringify(value));
await json('Identity/Passkeys.json', {
  Enabled: true,
  Origin: origin,
  RpId: 'localhost',
});
await json('Identity/InitialAdministrator.json', {
  UserName: 'admin',
  Password: password,
  Email: 'admin@example.invalid',
});
await json('Identity/Authentication.json', {
  SamlEnabled: true,
  SamlEntityId: 'urn:example:synthetic',
  SamlPublicBaseUrl: origin,
  SamlSsoUrl: 'https://idp.example.invalid/saml',
  SamlIdpIssuer: 'urn:example:synthetic-idp',
});
await json('AppSettings/WebServer.json', {
  Root: {
    HttpPorts: '',
    HttpsPorts: '',
    LocalHostOnly: true,
    IsDevelopmentMode: false,
  },
});
await json('FileCenter/Settings.json', {
  PIN: '',
  WebSiteTitle: 'vFileCenter synthetic passkey QA',
  SmtpHostname: '',
});
const processApp = spawn(
  'dotnet',
  [
    path.join(publish, 'VehicleVision.Internal.vFileCenter.dll'),
    '--web',
    '--urls',
    origin,
  ],
  {
    cwd: publish,
    stdio: ['ignore', 'pipe', 'pipe'],
    env: {
      ...process.env,
      FILECENTER_DATA_ROOT: dataRoot,
      CORES_LOCAL_DIRECTORY: path.join(dataRoot, 'Local'),
      FILECENTER_LOCAL_PASSWORD_ALLOWED_CIDRS: '127.0.0.1/32,::1/128',
      FILECENTER_TRUSTED_PROXY_IPS: '',
      FILECENTER_DATABASE_PROVIDER: 'SQLite',
      FILECENTER_DATABASE_CONNECTION_STRING: `Data Source=${path.join(dataRoot, 'Local/App_VehicleVision.Internal.FileCenter/Drive.db')};Pooling=False`,
      FILECENTER_SESSION_PROVIDER: 'Inproc',
      FILECENTER_FILE_STORAGE_PROVIDER: 'Local',
      WEBSITE_SITE_NAME: '',
      WEBSITE_INSTANCE_ID: '',
      ASPNETCORE_Kestrel__Certificates__Default__Path: cert,
      ASPNETCORE_Kestrel__Certificates__Default__Password:
        'Synthetic-cert-only!123',
    },
  },
);
let diagnostic = '';
for (const stream of [processApp.stdout, processApp.stderr])
  stream.on('data', (chunk) => {
    diagnostic = (diagnostic + chunk).slice(-5000);
  });
const browser = await chromium.launch({ headless: true });
try {
  // Trust exception is limited to this disposable generated localhost certificate, never real URLs.
  const context = await browser.newContext({ ignoreHTTPSErrors: true });
  let ready = false;
  for (let i = 0; i < 90; i++) {
    try {
      ready = (await context.request.get(origin + '/healthz')).ok();
    } catch {
      /* app startup */
    }
    if (ready) break;
    if (processApp.exitCode !== null) break;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  assert.ok(ready, `Synthetic server did not start: ${diagnostic}`);
  const page = await context.newPage();
  const linkAppearance = (link) =>
    link.evaluate((element) => {
      const style = getComputedStyle(element);
      const { width, height } = element.getBoundingClientRect();
      return {
        background: style.backgroundColor,
        color: style.color,
        decoration: style.textDecorationLine,
        size: [width, height, style.fontSize, style.fontWeight],
      };
    });
  const tokenColor = (token) =>
    page.evaluate((name) => {
      const sample = document.createElement('span');
      sample.style.color = 'var(' + name + ')';
      document.body.append(sample);
      const color = getComputedStyle(sample).color;
      sample.remove();
      return color;
    }, token);
  const client = await context.newCDPSession(page);
  await client.send('WebAuthn.enable');
  const { authenticatorId } = await client.send(
    'WebAuthn.addVirtualAuthenticator',
    {
      options: {
        protocol: 'ctap2',
        transport: 'internal',
        hasResidentKey: true,
        hasUserVerification: true,
        isUserVerified: true,
        automaticPresenceSimulation: true,
      },
    },
  );
  await page.goto(origin + '/Account/Login');
  assert.equal(await page.getByRole('tab').count(), 3);
  const loginHeading = page.getByRole('heading', {
    name: 'ログイン',
    exact: true,
  });
  const loginThemes = page.getByRole('group', { name: '表示テーマ' });
  const ssoTab = page.getByRole('tab', { name: 'SSO', exact: true });
  for (const theme of ['light', 'dark']) {
    await page.setViewportSize({ width: 1440, height: 900 });
    await ssoTab.click();
    const themeButton = loginThemes.locator(`[data-theme-set="${theme}"]`);
    await themeButton.click();
    assert.equal(await themeButton.getAttribute('aria-pressed'), 'true');
    assert.equal(
      await themeButton.evaluate((button) => getComputedStyle(button).color),
      'rgb(23, 24, 75)',
    );
    assert.deepEqual(
      await loginHeading.evaluate((heading) => {
        const style = getComputedStyle(heading);
        return [style.fontSize, style.lineHeight];
      }),
      ['28px', '39.2px'],
    );
    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({
      path: path.join(output, `login-sso-${theme}.png`),
      animations: 'disabled',
    });
    for (const name of ['Google Workspace でログイン', 'ソースコード']) {
      const link = page.getByRole('link', { name, exact: true });
      await page.mouse.move(0, 0);
      const before = await linkAppearance(link);
      await link.hover();
      const hovered = await linkAppearance(link);
      assert.equal(hovered.decoration, 'none');
      assert.deepEqual(hovered.size, before.size);
      if (name === 'ソースコード') {
        assert.equal(
          hovered.background,
          await tokenColor('--color-primary-subtle'),
        );
        assert.notEqual(hovered.background, before.background);
      }
    }
    await page.getByRole('link', { name: 'ソースコード', exact: true }).focus();
    await page.keyboard.press('Tab');
    const terms = page.getByRole('link', { name: '使用条件', exact: true });
    assert.ok(
      await terms.evaluate(
        (element) =>
          element.matches(':focus-visible') &&
          getComputedStyle(element).outlineStyle !== 'none',
      ),
      `${theme}: missing keyboard focus on the footer link`,
    );
    assert.equal(
      (await linkAppearance(terms)).background,
      await tokenColor('--color-primary-subtle'),
    );
    const alert = await page.evaluateHandle(() => {
      const element = document.createElement('div');
      element.className = 'uk-alert';
      const anchor = document.createElement('a');
      anchor.className = 'vv-link vv-link-underlined';
      anchor.href = '#main-content';
      anchor.textContent = '下線を維持する検証用リンク';
      element.append(anchor);
      document.querySelector('main').append(element);
      return element;
    });
    const alertLink = page.getByRole('link', {
      name: '下線を維持する検証用リンク',
    });
    assert.equal(
      await alertLink.evaluate(
        (element) => getComputedStyle(element).textDecorationLine,
      ),
      'underline',
    );
    await alertLink.hover();
    assert.equal(
      await alertLink.evaluate(
        (element) => getComputedStyle(element).textDecorationLine,
      ),
      'underline',
    );
    assert.equal(
      (await linkAppearance(alertLink)).background,
      await tokenColor('--color-primary-subtle'),
    );
    await alert.evaluate((element) => element.remove());
    await alert.dispose();
    for (const width of [1440, 320]) {
      await page.setViewportSize({ width, height: 1100 });
      assert.ok(
        await loginThemes.isVisible(),
        `${theme}/${width}: theme controls hidden`,
      );
      assert.equal(await page.locator('[data-nav-toggle]').isVisible(), false);
      const passkeyTab = page.getByRole('tab', {
        name: 'Passkey',
        exact: true,
      });
      await passkeyTab.click();
      await page.evaluate(() => document.fonts.ready);
      assert.equal(
        await passkeyTab.evaluate((button) => {
          const label = document.createRange();
          label.selectNodeContents(button);
          return label.getClientRects().length;
        }),
        1,
        `${theme}/${width}: Passkey tab label wraps`,
      );
      assert.ok(
        await page.evaluate(
          () => document.documentElement.scrollWidth <= innerWidth,
        ),
        `${theme}/${width}: horizontal overflow`,
      );
      await page.screenshot({
        path: path.join(output, `login-${theme}-${width}.png`),
        fullPage: true,
      });
    }
  }
  const tab = page.getByRole('tab', { name: 'Passkey', exact: true });
  await tab.focus();
  await page.keyboard.press('Home');
  assert.equal(
    await page
      .getByRole('tab', { name: 'SSO', exact: true })
      .getAttribute('aria-selected'),
    'true',
  );
  await page.keyboard.press('End');
  assert.equal(await tab.getAttribute('aria-selected'), 'true');
  const nojs = await browser.newContext({
    ignoreHTTPSErrors: true,
    javaScriptEnabled: false,
  });
  const plain = await nojs.newPage();
  await plain.goto(origin + '/Account/Login');
  assert.equal(await plain.locator('[data-vv-login-panel]:visible').count(), 3);
  assert.equal(await plain.getByRole('tab').count(), 0);
  await nojs.close();
  await page.setViewportSize({ width: 1440, height: 1100 });
  const missing = await page.goto(origin + '/unknown-vfilecenter-page');
  assert.equal(missing.status(), 404);
  await page.getByRole('heading', { name: 'ページが見つかりません' }).waitFor();
  assert.equal(
    await page.getByRole('link', { name: 'トップに戻る' }).getAttribute('href'),
    '/',
  );
  const apiRequest = await context.request.get(origin + '/Explorer', {
    headers: { Accept: 'application/json' },
    maxRedirects: 0,
  });
  assert.equal(apiRequest.status(), 401);

  const passwordDestination = '/?resume=password%20login';
  await context.addCookies([
    { name: 'VehicleVision.FileCenter', value: 'expired-ticket', url: origin },
  ]);
  await page.goto(origin + passwordDestination);
  assert.equal(new URL(page.url()).pathname, '/Account/Login');
  assert.equal(
    new URL(page.url()).searchParams.get('ReturnUrl'),
    passwordDestination,
  );
  assert.equal(
    await page.getByRole('group', { name: '文字サイズ' }).count(),
    0,
  );
  assert.equal(
    await page
      .getByText('ログイン後に「共有エクスプローラー」を開きます。')
      .count(),
    0,
  );
  await page.getByRole('tab', { name: 'ID/PW', exact: true }).click();
  const local = page.locator('[data-vv-login-panel="local"]');
  await local.getByLabel('ユーザーID', { exact: true }).fill('admin');
  await local.getByLabel('パスワード', { exact: true }).fill(password);
  await local.getByRole('button', { name: 'ログイン', exact: true }).click();
  await page.waitForURL(origin + passwordDestination);
  const header = page.getByRole('banner');
  const menuToggle = header.getByRole('button', {
    name: 'メニュー',
    exact: true,
  });
  const mainNav = header.getByRole('navigation', {
    name: 'メインナビゲーション',
  });
  const logout = header.getByRole('button', {
    name: 'ログアウト',
    exact: true,
  });
  const account = header.getByRole('button', { name: 'アカウントメニュー' });
  const themes = header.getByRole('group', { name: '表示テーマ' });
  const sizes = header.getByRole('group', { name: '文字サイズ' });
  const launcher = header.getByRole('button', { name: 'アプリランチャー' });
  await launcher.click();
  const launcherLink = header
    .getByRole('navigation', { name: 'アプリランチャー' })
    .getByRole('link')
    .first();
  assert.equal(await launcherLink.getAttribute('target'), '_blank');
  assert.equal(await launcherLink.getAttribute('rel'), 'noopener noreferrer');
  await page.keyboard.press('Escape');
  assert.deepEqual(
    await account.evaluate((button) => {
      const style = getComputedStyle(button);
      return [style.borderTopWidth, style.fontSize, style.fontWeight];
    }),
    ['0px', '14px', '400'],
  );
  for (const width of [1440, 320]) {
    await page.setViewportSize({ width, height: 900 });
    const narrow = width === 320;
    assert.equal(await menuToggle.count(), 0);
    assert.equal(await mainNav.isVisible(), true);
    assert.equal(await logout.count(), 0);
    const [textBox, themeBox, accountBox, launcherBox] = await Promise.all([
      sizes.boundingBox(),
      themes.boundingBox(),
      account.boundingBox(),
      launcher.boundingBox(),
    ]);
    assert.ok(textBox && themeBox && accountBox && launcherBox);
    if (!narrow) {
      assert.ok(
        textBox.x < themeBox.x &&
          themeBox.x < accountBox.x &&
          accountBox.x < launcherBox.x,
      );
      assert.ok(Math.abs(textBox.y - launcherBox.y) < 8);
    }
    if (narrow) await account.press('Enter');
    else await account.click();
    const accountLinks = header.locator('.app-account-menu');
    const settingsLink = accountLinks.getByRole('link', { name: '二要素認証' });
    await settingsLink.waitFor();
    const logoutAction = accountLinks.getByRole('button', {
      name: 'ログアウト',
    });
    await logoutAction.waitFor();
    assert.equal(
      await logoutAction.evaluate((button) => button.form.method),
      'post',
    );
    const menuRowStyle = (locator) =>
      locator.evaluate((element) => {
        const style = getComputedStyle(element);
        return [
          element.getBoundingClientRect().width,
          style.padding,
          style.fontSize,
          style.lineHeight,
          style.borderTopWidth,
        ];
      });
    assert.deepEqual(
      await menuRowStyle(logoutAction),
      await menuRowStyle(settingsLink),
    );
    const menuBounds = await accountLinks.boundingBox();
    assert.ok(
      menuBounds &&
        menuBounds.x >= 0 &&
        menuBounds.x + menuBounds.width <= width,
    );
    assert.ok(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    await page.keyboard.press('Escape');
    await accountLinks.waitFor({ state: 'hidden' });
  }
  await page.setViewportSize({ width: 1440, height: 900 });
  await themes.getByRole('button', { name: 'ダーク' }).click();
  await page.evaluate(() => document.fonts.ready);
  const textSize = page.getByRole('group', { name: '文字サイズ' });
  const sizeButton = (name) =>
    textSize.getByRole('button', { name, exact: true });
  const fontSize = (locator) =>
    locator.evaluate((element) =>
      parseFloat(getComputedStyle(element).fontSize),
    );
  const explorerTitle = page.getByRole('heading', {
    name: '共有エクスプローラー',
  });
  const bodyText = page.locator('.drive-empty p');
  const sidebarLink = page.getByRole('link', {
    name: 'サイト一覧',
    exact: true,
  });
  const mediumSizes = await Promise.all([
    fontSize(explorerTitle),
    fontSize(bodyText),
  ]);
  const navSizes = await Promise.all([
    fontSize(mainNav),
    fontSize(sidebarLink),
  ]);
  assert.deepEqual(mediumSizes, [28, 16]);
  assert.equal(await sizeButton('中').getAttribute('aria-pressed'), 'true');
  for (const theme of ['ライト', 'ダーク']) {
    await themes.getByRole('button', { name: theme, exact: true }).click();
    const current = mainNav.getByRole('link', { name: '共有エクスプローラー' });
    const send = mainNav.getByRole('link', { name: 'ファイルを送る' });
    const headerHover = await tokenColor('--color-primary-hover');
    assert.equal(await current.getAttribute('aria-current'), 'page');
    const active = await linkAppearance(current);
    assert.equal(active.background, 'rgb(255, 255, 255)');
    assert.equal(active.color, 'rgb(23, 39, 70)');
    assert.equal(active.decoration, 'none');
    const before = await linkAppearance(send);
    await send.hover();
    const hovered = await linkAppearance(send);
    assert.equal(hovered.background, headerHover);
    assert.equal(hovered.color, await tokenColor('--color-on-fill'));
    assert.equal(hovered.decoration, 'none');
    assert.deepEqual(hovered.size, before.size);
    assert.deepEqual(await linkAppearance(current), active);
    for (const [label, scale] of [
      ['小', 0.875],
      ['大', 1.125],
      ['中', 1],
    ]) {
      const button = sizeButton(label);
      await button.press('Space');
      assert.equal(await button.getAttribute('aria-pressed'), 'true');
      assert.ok(
        await button.evaluate((element) => document.activeElement === element),
      );
      assert.deepEqual(
        await Promise.all([fontSize(explorerTitle), fontSize(bodyText)]),
        mediumSizes.map((size) => size * scale),
      );
      assert.deepEqual(
        await Promise.all([fontSize(mainNav), fontSize(sidebarLink)]),
        navSizes,
      );
    }
  }
  await sizeButton('大').click();
  await page.reload();
  assert.equal(await sizeButton('大').getAttribute('aria-pressed'), 'true');
  assert.equal(await fontSize(explorerTitle), 31.5);
  await page.evaluate(() => document.activeElement.blur());
  await page.screenshot({
    path: path.join(output, 'header-authenticated-dark.png'),
    animations: 'disabled',
  });
  await page.getByRole('button', { name: '新しいサイト', exact: true }).click();
  await page.getByLabel('サイト名', { exact: true }).fill('共有の確認');
  await page.getByRole('button', { name: '作成する', exact: true }).click();
  await page.waitForURL('**/Explorer/Site/*');
  const siteUrl = page.url();
  for (const width of [1440, 320]) {
    await page.setViewportSize({ width, height: 900 });
    assert.equal(await sizeButton('大').getAttribute('aria-pressed'), 'true');
    assert.ok(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    const share = page.getByRole('link', { name: '共有', exact: true });
    await share.click();
    const sharingDialog = page.getByRole('dialog', {
      name: '共有の確認 の共有',
    });
    await sharingDialog.waitFor({ state: 'visible' });
    await sharingDialog
      .getByRole('heading', { name: 'ゲストアップロード受付' })
      .waitFor();
    assert.equal(await fontSize(sharingDialog.locator('h2')), 22.5);
    assert.equal(
      await fontSize(
        sharingDialog.getByRole('cell', { name: '所有者', exact: true }),
      ),
      15.75,
    );
    assert.ok(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
    );
    await page.keyboard.press('Escape');
    await sharingDialog.waitFor({ state: 'hidden' });
    await page.waitForURL(siteUrl);
    assert.ok(await share.evaluate((link) => document.activeElement === link));
  }
  await page.setViewportSize({ width: 1440, height: 1100 });
  await page.goto(origin + '/Passkey');
  await page.screenshot({
    path: path.join(output, 'manage-empty.png'),
    fullPage: true,
  });
  await page.getByLabel('登録名・新しい名前').fill('Synthetic test key');
  await page.getByLabel('現在のパスワード', { exact: false }).fill(password);
  await page
    .getByRole('button', { name: 'パスワードで本人確認して続ける' })
    .click();
  await page.waitForURL('**/Account/Login');
  assert.equal(
    (await client.send('WebAuthn.getCredentials', { authenticatorId }))
      .credentials.length,
    1,
  );
  const login = async () => {
    const destination = '/Explorer?resume=passkey%20login';
    await page.goto(origin + destination);
    assert.equal(
      new URL(page.url()).searchParams.get('ReturnUrl'),
      destination,
    );
    await page.getByRole('tab', { name: 'Passkey', exact: true }).click();
    await page
      .locator('[data-vv-login-panel="passkey"]')
      .getByLabel('ユーザーID', { exact: true })
      .fill('admin');
    await page
      .getByRole('button', { name: 'パスキーでログイン', exact: true })
      .click();
    await page.waitForURL(origin + destination);
  };
  await login();
  for (const operation of ['rename', 'remove']) {
    await page.goto(origin + '/Passkey');
    await page.getByLabel('操作', { exact: true }).selectOption(operation);
    await page.getByLabel('変更・削除の対象').selectOption({ index: 1 });
    await page.getByLabel('登録名・新しい名前').fill('Renamed synthetic key');
    await page
      .getByRole('button', { name: '登録済みパスキーで本人確認して続ける' })
      .click();
    await page.waitForURL('**/Account/Login');
    if (operation === 'rename') await login();
  }
  await page.getByRole('tab', { name: 'Passkey', exact: true }).click();
  await page
    .locator('[data-vv-login-panel="passkey"]')
    .getByLabel('ユーザーID', { exact: true })
    .fill('admin');
  await page
    .getByRole('button', { name: 'パスキーでログイン', exact: true })
    .click();
  await page
    .locator('[data-passkey-status]')
    .filter({ hasText: '認証できませんでした' })
    .waitFor();
  assert.ok(page.url().endsWith('/Account/Login'));
  await writeFile(
    path.join(output, 'result.json'),
    JSON.stringify(
      {
        syntheticOnly: true,
        realDevice: false,
        production: false,
        checks: [
          '3tabs',
          'light-dark-1440-320-no-overflow',
          'keyboard',
          'sharedLinkHoverLightDarkAndKeyboard',
          'noJS',
          'custom404',
          'expiredPasswordSessionReturn',
          'workTextSizeDefaultKeyboardLightDarkPersistenceAndNarrow',
          'sharingDialogAndFocusReturn',
          'passkeyReturnUrl',
          'passwordFresh',
          'nativeVirtualAuthenticatorRegistration',
          'passkeyLogin',
          'passkeyFreshRename',
          'passkeyFreshDelete',
          'deletedCredentialRejected',
        ],
      },
      null,
      2,
    ),
  );
  console.log(
    'PASS disposable HTTPS browser/native virtual-authenticator flows and responsive UI',
  );
} finally {
  await browser.close();
  processApp.kill('SIGTERM');
}
