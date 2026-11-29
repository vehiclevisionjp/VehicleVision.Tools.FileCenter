/* 本文の文字サイズを、アプリ固有のキーで保存する。 */
(() => {
  const key = document.currentScript?.dataset.key;
  const sizes = ['small', 'medium', 'large'];
  const root = document.documentElement;
  const selector = 'button[data-vv-text-size-set]';

  function apply(size) {
    root.dataset.vvTextSize = size;
    for (const button of document.querySelectorAll(selector)) {
      button.setAttribute('aria-pressed', String(button.dataset.vvTextSizeSet === size));
    }
  }

  let saved;
  try {
    if (key) saved = localStorage.getItem(key);
  } catch {
    // 保存できない場合も、ページ内では切り替えられる。
  }
  apply(sizes.includes(saved) ? saved : 'medium');

  document.addEventListener('click', event => {
    const size = event.target.closest(selector)?.dataset.vvTextSizeSet;
    if (!sizes.includes(size)) return;
    apply(size);
    try {
      if (key) localStorage.setItem(key, size);
    } catch {
      // 保存の失敗で、表示中の選択を戻さない。
    }
  });
})();
