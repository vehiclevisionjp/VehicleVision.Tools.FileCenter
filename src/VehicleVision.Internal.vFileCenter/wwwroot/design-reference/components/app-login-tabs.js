/* 表示だけを切り替える。認証・送信・保存・provider可否はアプリ側の責務。 */
(function () {
  'use strict';
  function enhance(root) {
    if (root.hasAttribute('data-vv-login-ready')) return;
    var panels = Array.from(root.children).filter(function (node) { return node.hasAttribute('data-vv-login-panel'); });
    // 利用可能な両providerをサーバーが描画した場合だけタブ化する。
    if (panels.length !== 2) return;
    var sso = panels.find(function (node) { return node.getAttribute('data-vv-login-panel') === 'sso'; });
    var local = panels.find(function (node) { return node.getAttribute('data-vv-login-panel') === 'local'; });
    if (!sso || !local) return;
    panels = [sso, local];
    if (panels.some(function (panel) { return !panel.id || document.getElementById(panel.id) !== panel || document.getElementById(panel.id + '-tab') || !panel.getAttribute('data-vv-login-label'); })) return;
    var tabs = document.createElement('div');
    tabs.className = 'vv-login-tabs';
    tabs.setAttribute('role', 'tablist');
    tabs.setAttribute('aria-label', 'ログイン方法');
    var buttons = panels.map(function (panel, index) {
      var button = document.createElement('button');
      button.type = 'button';
      button.id = panel.id + '-tab';
      button.textContent = panel.getAttribute('data-vv-login-label');
      button.setAttribute('role', 'tab');
      button.setAttribute('aria-controls', panel.id);
      panel.setAttribute('role', 'tabpanel');
      panel.setAttribute('aria-labelledby', button.id);
      button.addEventListener('click', function () { activate(index, false); });
      button.addEventListener('keydown', function (event) {
        var next = event.key === 'Home' ? 0 : event.key === 'End' ? 1 :
          (event.key === 'ArrowLeft' || event.key === 'ArrowRight') ? 1 - index : -1;
        if (next < 0) return;
        event.preventDefault();
        activate(next, true);
      });
      tabs.appendChild(button);
      return button;
    });
    function activate(index, focus) {
      panels.forEach(function (panel, i) { panel.hidden = i !== index; });
      buttons.forEach(function (button, i) {
        button.setAttribute('aria-selected', String(i === index));
        button.tabIndex = i === index ? 0 : -1;
      });
      root.setAttribute('data-vv-login-selected', index === 0 ? 'sso' : 'local');
      if (focus) buttons[index].focus();
    }
    root.insertBefore(tabs, root.firstChild);
    root.setAttribute('data-vv-login-ready', '');
    // hidden内のrequired検証も可視の選択先へ戻す。入力DOM/値は移動・複製しない。
    panels.forEach(function (panel, index) { panel.addEventListener('invalid', function () { activate(index, false); }, true); });
    var active = panels.findIndex(function (panel) { return panel.contains(document.activeElement); });
    activate(root.getAttribute('data-vv-login-selected') === 'local' || active === 1 ? 1 : 0, false);
  }
  function initialize() { document.querySelectorAll('[data-vv-login-tabs]').forEach(enhance); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true });
  else initialize();
}());
