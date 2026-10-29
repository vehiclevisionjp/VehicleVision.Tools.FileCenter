import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { JSDOM } from 'jsdom';

const script = await readFile(
  new URL('../../wwwroot/dist/js/site.js', import.meta.url),
  'utf8',
);
function page(html) {
  const dom = new JSDOM(html + '<p id="action-status" role="status"></p>', {
    runScripts: 'outside-only',
    pretendToBeVisual: true,
    url: 'http://localhost/',
  });
  dom.window.matchMedia = () => ({
    matches: false,
    addEventListener() {},
    removeEventListener() {},
  });
  dom.window.ResizeObserver = class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
  dom.window.eval(script);
  return dom;
}
const tick = () => new Promise((resolve) => setTimeout(resolve, 0));

test('clipboard copies the chosen target and reports success after completion', async () => {
  const dom = page(
    '<button data-copy-target="second">Copy</button><textarea id="first">wrong</textarea><textarea id="second">correct</textarea>',
  );
  try {
    let copied;
    Object.defineProperty(dom.window.navigator, 'clipboard', {
      value: {
        writeText: async (value) => {
          copied = value;
        },
      },
    });
    dom.window.document.querySelector('button').click();
    await tick();
    assert.equal(copied, 'correct');
    assert.match(
      dom.window.document.getElementById('action-status').textContent,
      /コピーしました/,
    );
    assert.equal(dom.window.document.querySelector('button').disabled, false);
  } finally {
    dom.window.close();
  }
});

test('HTTP fallback checks copy result and offers manual selection on failure', async () => {
  for (const result of [true, false]) {
    const dom = page(
      '<button data-copy-target="textbody">Copy</button><textarea id="textbody">payload</textarea>',
    );
    try {
      let calls = 0;
      dom.window.document.execCommand = (command) => {
        assert.equal(command, 'copy');
        calls++;
        return result;
      };
      dom.window.document.querySelector('button').click();
      await tick();
      assert.equal(calls, 1);
      const status =
        dom.window.document.getElementById('action-status').textContent;
      assert.match(status, result ? /コピーしました/ : /コピーできません/);
      if (!result)
        assert.equal(dom.window.document.activeElement.id, 'textbody');
    } finally {
      dom.window.close();
    }
  }
});

test('denied Clipboard API falls back to selection copy', async () => {
  const dom = page(
    '<button data-copy-target="textbody">Copy</button><textarea id="textbody">payload</textarea>',
  );
  try {
    Object.defineProperty(dom.window.navigator, 'clipboard', {
      value: {
        writeText: async () => {
          throw new Error('Denied');
        },
      },
    });
    dom.window.document.execCommand = () => true;
    dom.window.document.querySelector('button').click();
    await tick();
    assert.match(
      dom.window.document.getElementById('action-status').textContent,
      /コピーしました/,
    );
  } finally {
    dom.window.close();
  }
});

test('file selection reveals the next row and updates directory visibility safely', () => {
  const dom = page(
    '<div data-upload-row><div class="file"><input type="file" data-upload-input><span data-file-name></span></div><div data-upload-directory hidden></div></div><div data-upload-row hidden></div>',
  );
  try {
    const { document, Event } = dom.window;
    const input = document.querySelector('input');
    Object.defineProperty(input, 'files', {
      configurable: true,
      value: [{ name: '<img src=x>.txt' }, { name: 'second.txt' }],
    });
    input.dispatchEvent(new Event('change'));
    assert.equal(
      document.querySelectorAll('[data-upload-row]')[1].hidden,
      false,
    );
    assert.equal(
      document.querySelector('[data-upload-directory]').hidden,
      false,
    );
    assert.match(
      document.querySelector('[data-file-name]').textContent,
      /2 個のファイル/,
    );
    assert.equal(document.querySelector('[data-file-name] img'), null);
    Object.defineProperty(input, 'files', { value: [] });
    input.dispatchEvent(new Event('change'));
    assert.equal(
      document.querySelector('[data-upload-directory]').hidden,
      true,
    );
    assert.match(
      document.querySelector('[data-file-name]').textContent,
      /選択されていません/,
    );
  } finally {
    dom.window.close();
  }
});

test('valid submissions prevent repeats; invalid forms and back navigation recover', () => {
  const dom = page(
    '<form data-submit-once><input required><button data-submit-button>Send</button></form>',
  );
  try {
    const { document, Event } = dom.window;
    const form = document.querySelector('form');
    const button = document.querySelector('button');
    const submit = () =>
      form.dispatchEvent(new Event('submit', { cancelable: true }));
    submit();
    assert.equal(button.classList.contains('is-submitting'), false);
    document.querySelector('input').value = 'valid';
    assert.equal(submit(), true);
    assert.equal(button.classList.contains('is-submitting'), true);
    assert.equal(button.disabled, false);
    assert.equal(submit(), false);
    dom.window.dispatchEvent(new Event('pageshow'));
    assert.equal(button.classList.contains('is-submitting'), false);
    assert.equal(form.hasAttribute('aria-busy'), false);
    assert.equal(submit(), true);
  } finally {
    dom.window.close();
  }
});

test('mobile menu toggles expanded state without globals or jQuery', () => {
  const dom = page(
    '<button data-nav-toggle aria-controls="nav" aria-expanded="false"></button><div id="nav"></div>',
  );
  try {
    const button = dom.window.document.querySelector('button');
    button.click();
    assert.equal(button.getAttribute('aria-expanded'), 'true');
    assert.equal(
      dom.window.document.getElementById('nav').classList.contains('is-open'),
      true,
    );
    button.click();
    assert.equal(button.getAttribute('aria-expanded'), 'false');
    assert.equal(dom.window.jQuery, undefined);
  } finally {
    dom.window.close();
  }
});

test('Escape closes an open mobile menu and restores keyboard focus', () => {
  const dom = page(
    '<button data-nav-toggle aria-controls="nav" aria-expanded="false"></button><div id="nav"><a href="/">Link</a></div>',
  );
  try {
    const button = dom.window.document.querySelector('button');
    button.click();
    dom.window.document.querySelector('a').focus();
    dom.window.document.dispatchEvent(
      new dom.window.KeyboardEvent('keydown', { key: 'Escape' }),
    );
    assert.equal(button.getAttribute('aria-expanded'), 'false');
    assert.equal(dom.window.document.activeElement, button);
  } finally {
    dom.window.close();
  }
});

test('cancelled submissions remain available for retry', () => {
  const dom = page(
    '<form data-submit-once><button data-submit-button>Send</button></form>',
  );
  try {
    const form = dom.window.document.querySelector('form');
    const event = new dom.window.Event('submit', { cancelable: true });
    event.preventDefault();
    form.dispatchEvent(event);
    assert.equal(form.hasAttribute('aria-busy'), false);
    assert.equal(form.dataset.submitting, undefined);
  } finally {
    dom.window.close();
  }
});

test('restored file selections initialize labels and show additional slots', () => {
  const dom = new JSDOM(
    '<div data-upload-row><input type="file" data-upload-input><span data-file-name></span><div data-upload-directory hidden></div></div><div data-upload-row hidden></div>',
    {
      runScripts: 'outside-only',
      pretendToBeVisual: true,
      url: 'http://localhost/',
    },
  );
  try {
    const input = dom.window.document.querySelector('input');
    Object.defineProperty(input, 'files', {
      value: [{ name: 'restored.txt' }],
    });
    dom.window.matchMedia = () => ({
      matches: false,
      addEventListener() {},
      removeEventListener() {},
    });
    dom.window.ResizeObserver = class {
      observe() {}
      disconnect() {}
    };
    dom.window.eval(script);
    assert.match(
      dom.window.document.querySelector('[data-file-name]').textContent,
      /restored.txt/,
    );
    assert.equal(
      dom.window.document.querySelectorAll('[data-upload-row]')[1].hidden,
      false,
    );
  } finally {
    dom.window.close();
  }
});

test('missing copy targets do not lock the button or show false success', () => {
  const dom = page('<button data-copy-target="missing">Copy</button>');
  try {
    const button = dom.window.document.querySelector('button');
    button.click();
    assert.equal(button.disabled, false);
    assert.equal(
      dom.window.document.getElementById('action-status').textContent,
      '',
    );
  } finally {
    dom.window.close();
  }
});
