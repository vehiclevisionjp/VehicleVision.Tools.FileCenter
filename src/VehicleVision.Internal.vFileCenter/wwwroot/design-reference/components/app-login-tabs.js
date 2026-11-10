/* 表示だけを切り替える。認証・送信・保存・provider可否はアプリ側の責務。 */
(function () {
  'use strict';
  function enhance(root) {
    if (root.hasAttribute('data-vv-login-ready')) return;
    var panels = Array.from(root.children).filter(function (node) { return node.hasAttribute('data-vv-login-panel') && !node.hidden; });
    // サーバーが利用可能として描画した2〜3方式だけをタブ化する。
    var order = ['sso', 'local', 'passkey'];
    var methods = panels.map(function (panel) { return panel.getAttribute('data-vv-login-panel'); });
    if (panels.length < 2 || panels.length > 3 || new Set(methods).size !== panels.length ||
        methods.some(function (method) { return order.indexOf(method) < 0; })) return;
    panels.sort(function (a, b) { return order.indexOf(a.getAttribute('data-vv-login-panel')) - order.indexOf(b.getAttribute('data-vv-login-panel')); });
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
        var next = event.key === 'Home' ? 0 : event.key === 'End' ? panels.length - 1 :
          event.key === 'ArrowLeft' ? (index + panels.length - 1) % panels.length :
          event.key === 'ArrowRight' ? (index + 1) % panels.length : -1;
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
      root.setAttribute('data-vv-login-selected', panels[index].getAttribute('data-vv-login-panel'));
      if (focus) buttons[index].focus();
    }
    root.insertBefore(tabs, root.firstChild);
    root.setAttribute('data-vv-login-ready', '');
    // hidden内のrequired検証も可視の選択先へ戻す。入力DOM/値は移動・複製しない。
    panels.forEach(function (panel, index) { panel.addEventListener('invalid', function () { activate(index, false); }, true); });
    var active = panels.findIndex(function (panel) { return panel.contains(document.activeElement); });
    var selected = panels.findIndex(function (panel) { return panel.getAttribute('data-vv-login-panel') === root.getAttribute('data-vv-login-selected'); });
    activate(active >= 0 ? active : selected >= 0 ? selected : 0, false);
  }
  function initialize() { document.querySelectorAll('[data-vv-login-tabs]').forEach(enhance); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true });
  else initialize();
}());
