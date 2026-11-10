/* 最初の描画前に読み込む明示型テーマの初期化。defer/asyncを付けない。
   app-theme.jsと同じdata-keyを指定。旧キーの移行時だけdata-legacy-keyを指定できる。 */
(function () {
  var script = document.currentScript;
  var key = (script && script.dataset.key) || 'vv-app-theme';
  var legacy = script && script.dataset.legacyKey;
  var preference = 'light';
  try {
    var saved = localStorage.getItem(key);
    if (saved === null && legacy && legacy !== key) {
      saved = localStorage.getItem(legacy);
      if (saved === 'light' || saved === 'dark' || saved === 'auto') {
        try { localStorage.setItem(key, saved); } catch (e) { /* 読めた旧選択は、保存失敗時も今回の表示へ使う */ }
      }
    }
    if (saved === 'dark' || saved === 'auto') preference = saved;
  } catch (e) { /* 保存が使えなければ既定のライト */ }
  var dark = preference === 'dark';
  if (preference === 'auto') {
    try { dark = window.matchMedia('(prefers-color-scheme: dark)').matches; } catch (e) { dark = false; }
  }
  document.documentElement.setAttribute('data-theme', dark ? 'dark' : 'light');
  document.documentElement.setAttribute('data-vv-theme-key', key);
  document.documentElement.setAttribute('data-vv-theme-preference', preference);
})();
