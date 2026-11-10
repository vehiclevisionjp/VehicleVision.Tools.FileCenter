// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { JSDOM } from 'jsdom';
import test from 'node:test';
const script = await readFile(
  new URL('../../wwwroot/dist/js/site.js', import.meta.url),
  'utf8',
);
const tick = () => new Promise((resolve) => setTimeout(resolve, 0));
function fixture(supported = true) {
  const dom = new JSDOM(
    '<form data-passkey-login data-options="/options" data-complete="/complete"><input name="__RequestVerificationToken" value="xsrf-test"><input name="userName" value="admin"><button type="button" data-passkey-login-button hidden>Login</button><p data-passkey-status role="status"></p></form>',
    {
      url: 'https://filecenter.example.invalid',
      runScripts: 'outside-only',
      pretendToBeVisual: true,
    },
  );
  const window = dom.window;
  window.matchMedia = () => ({
    matches: false,
    addEventListener() {},
    removeEventListener() {},
  });
  window.ResizeObserver = class {
    observe() {}
    disconnect() {}
  };
  Object.defineProperty(window, 'isSecureContext', { value: supported });
  window.PublicKeyCredential = class {
    static parseRequestOptionsFromJSON(value) {
      return value;
    }
    static parseCreationOptionsFromJSON(value) {
      return value;
    }
    toJSON() {
      return { type: 'public-key', rawId: 'synthetic-transport-only' };
    }
  };
  return dom;
}
test('unsupported browsers retain an explanation without offering a fake passkey button', () => {
  const dom = fixture(false);
  try {
    dom.window.eval(script);
    assert.equal(dom.window.document.querySelector('button').hidden, true);
    assert.match(
      dom.window.document.querySelector('[role="status"]').textContent,
      /利用できません/,
    );
  } finally {
    dom.window.close();
  }
});
test('cancelled native prompt consumes no completion request and allows retry', async () => {
  const dom = fixture();
  const calls = [];
  try {
    dom.window.fetch = async (url, options) => {
      calls.push({ url, options });
      return {
        ok: true,
        json: async () => ({ options: '{}', ticket: 'opaque' }),
      };
    };
    dom.window.navigator.credentials = {
      get: async () => {
        throw new dom.window.DOMException('Cancelled', 'NotAllowedError');
      },
    };
    dom.window.eval(script);
    const button = dom.window.document.querySelector('button');
    button.click();
    await tick();
    await tick();
    assert.equal(calls.length, 1);
    assert.equal(
      calls[0].options.body.get('__RequestVerificationToken'),
      'xsrf-test',
    );
    assert.equal(calls[0].options.body.get('userName'), 'admin');
    assert.equal(button.disabled, false);
    assert.match(
      dom.window.document.querySelector('[role="status"]').textContent,
      /中止/,
    );
  } finally {
    dom.window.close();
  }
});
test('completion transports only the server ticket and credential and refuses external redirects', async () => {
  const dom = fixture();
  const calls = [];
  try {
    dom.window.fetch = async (url, options) => {
      calls.push({ url, options });
      return {
        ok: true,
        json: async () =>
          url === '/options'
            ? { options: '{}', ticket: 'opaque' }
            : { redirect: 'https://evil.example.invalid' },
      };
    };
    dom.window.navigator.credentials = {
      get: async () => new dom.window.PublicKeyCredential(),
    };
    dom.window.eval(script);
    dom.window.document.querySelector('button').click();
    await tick();
    await tick();
    assert.equal(calls.length, 2);
    assert.equal(calls[1].options.body.get('ticket'), 'opaque');
    assert.equal(calls[1].options.body.has('userName'), false);
    assert.equal(calls[1].options.redirect, 'error');
    assert.equal(calls[1].options.credentials, 'same-origin');
    assert.match(
      dom.window.document.querySelector('[role="status"]').textContent,
      /移動先/,
    );
  } finally {
    dom.window.close();
  }
});
