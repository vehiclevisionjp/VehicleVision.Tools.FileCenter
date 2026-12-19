import { defineConfig } from 'vitepress'

export default defineConfig({
  lang: 'ja-JP',
  title: 'vFileCenter',
  description: 'vFileCenter でファイルを送る、受け取る、チームで共有するための操作ガイドと、サーバーの導入・運用手順。',
  base: '/VehicleVision.Tools.FileCenter/',
  srcDir: '.vitepress/site',
  appearance: true,
  cleanUrls: false,
  // The build source is generated from docs/*.md, so its Git timestamp is not authoritative.
  lastUpdated: false,
  head: [
    ['link', { rel: 'icon', type: 'image/svg+xml', href: '/VehicleVision.Tools.FileCenter/icons/vfilecenter/favicon.svg' }],
    ['link', { rel: 'apple-touch-icon', href: '/VehicleVision.Tools.FileCenter/icons/vfilecenter/icon-180.png' }]
  ],
  themeConfig: {
    logo: '/icons/vfilecenter/favicon.svg',
    nav: [
      { text: 'ホーム', link: '/' },
      { text: '操作', link: '/user-guide' },
      { text: '導入', link: '/deployment' },
      { text: '運用', link: '/operations' },
      { text: 'ライセンス', link: '/licensing' }
    ],
    sidebar: [
      { text: 'vFileCenter', items: [
        { text: 'ドキュメント', link: '/' },
        { text: 'ローカルで試す', link: '/getting-started' }
      ] },
      { text: '利用者・アカウント管理', items: [
        { text: '操作ガイド', link: '/user-guide' },
        { text: 'CSVインポート', link: '/account-import' }
      ] },
      { text: '導入・運用', items: [
        { text: '初期設定・認証・配備', link: '/deployment' },
        { text: 'パスワード認証の接続元制限', link: '/local-password-access' },
        { text: 'パスキーの設定', link: '/passkeys' },
        { text: 'Azure App Service・Blob', link: '/azure-storage' },
        { text: '運用・更新・復旧', link: '/operations' }
      ] },
      { text: '開発・構成', items: [
        { text: '開発・テスト・CI', link: '/development' },
        { text: 'ローカルLinux QA', link: '/container-qa' },
        { text: '構成と権限・データ', link: '/architecture' },
        { text: 'Cores の構成', link: '/cores' },
        { text: '著作権とライセンス', link: '/licensing' }
      ] }
    ],
    search: {
      provider: 'local',
      options: {
        translations: {
          button: { buttonText: '検索', buttonAriaLabel: 'ドキュメントを検索' },
          modal: {
            noResultsText: '検索結果がありません',
            resetButtonTitle: '検索をクリア',
            footer: { selectText: '選択', navigateText: '移動', closeText: '閉じる' }
          }
        }
      }
    },
    outline: { label: 'このページ', level: [2, 3] },
    docFooter: { prev: '前のページ', next: '次のページ' },
    lastUpdated: { text: '最終更新' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/vehiclevisionjp/VehicleVision.Tools.FileCenter' }],
    footer: { message: 'vFileCenter ドキュメント', copyright: '株式会社ピー・エム・シー ITソリューション事業部' }
  }
})
