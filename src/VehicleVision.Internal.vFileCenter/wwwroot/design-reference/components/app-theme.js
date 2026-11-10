/* アプリの表示テーマ(明示型): ライト / ダーク / システムに合わせる。コピーして使う。
   - 既定はライト。OS の設定には自動で従わない。利用者が「システムに合わせる」を選んだときだけ OS を見る。
   - <html data-theme> には、常に "light" か "dark" だけを入れる(CSS は css/colors-explicit.css)。選んだ値(light / dark / auto)は localStorage に保存する。
   - 最初の描画の前に data-theme を付けるインラインスクリプト(ちらつき防止)は、<head> に別に置く(サイトの「Web・ライト/ダーク」を参照)。
   使い方: <script src="app-theme.js" data-key="vv-questionnaire-theme"></script>   ← data-key はアプリごとに変える(<アプリ名>-theme)
   ボタン: data-theme-set="light|dark|auto"(3 択。選択中は aria-pressed="true")/ data-theme-toggle(アイコンボタン。ライト⇔ダーク。ダークのとき aria-pressed="true") */
(function () {
  var key = (document.currentScript && document.currentScript.dataset.key) || "vv-app-theme";
  var root = document.documentElement;
  var mq = window.matchMedia("(prefers-color-scheme: dark)");
  // initで旧キーを読めても移行保存が失敗する場合がある。同じアプリkeyの選択を引き継ぐ。
  var pref = root.getAttribute("data-vv-theme-key") === key ? root.getAttribute("data-vv-theme-preference") || "light" : "light";
  try { pref = localStorage.getItem(key) || pref; } catch (e) { /* 保存が使えない場合も、描画前に確定した選択を保持 */ }
  if (pref !== "dark" && pref !== "auto") pref = "light";

  function mode() { return pref === "auto" ? (mq.matches ? "dark" : "light") : pref; }
  function apply() {
    root.setAttribute("data-theme", mode());
    root.setAttribute("data-vv-theme-key", key);
    root.setAttribute("data-vv-theme-preference", pref);
    document.querySelectorAll("[data-theme-set]").forEach(function (b) { b.setAttribute("aria-pressed", String(b.dataset.themeSet === pref)); });
    document.querySelectorAll("[data-theme-toggle]").forEach(function (b) { b.setAttribute("aria-pressed", String(mode() === "dark")); });
  }
  function set(next) {
    pref = next === "dark" || next === "auto" ? next : "light";
    try { localStorage.setItem(key, pref); } catch (e) { /* 保存できなくても、この画面では切り替わる */ }
    apply();
  }

  document.addEventListener("click", function (e) {
    var b = e.target.closest("[data-theme-set], [data-theme-toggle]");
    if (!b) return;
    set(b.hasAttribute("data-theme-toggle") ? (mode() === "dark" ? "light" : "dark") : b.dataset.themeSet);
  });
  if (mq.addEventListener) mq.addEventListener("change", function () { if (pref === "auto") apply(); });   // 「システムに合わせる」のときだけ OS の変更を追う
  apply();
})();
