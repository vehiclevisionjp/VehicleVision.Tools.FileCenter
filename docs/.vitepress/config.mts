import { defineConfig } from 'vitepress'
import { siteBadge } from './reference/site-badge.mts'

process.env.VV_SITE_BADGE_REPO = 'VehicleVision.Internal.vFileCenter'

export default defineConfig({
  lang: 'ja-JP',
  title: 'vFileCenter',
  description: 'VehicleVision 社内ファイル送受信・共有システムの導入・操作・運用資料',
  base: '/',
  srcDir: '.vitepress/site',
  appearance: true,
  cleanUrls: true,
  // The build source is generated from docs/*.md, so its Git timestamp is not authoritative.
  lastUpdated: false,
  head: [
    ...siteBadge().filter(item => item[0] !== 'link' || item[1].rel !== 'icon'),
    ['link', { rel: 'icon', type: 'image/svg+xml', href: '/icons/vfilecenter/favicon.svg' }],
    ['link', { rel: 'apple-touch-icon', href: '/icons/vfilecenter/icon-180.png' }]
  ],
  themeConfig: {
    logo: '/icons/vfilecenter/favicon.svg',
    nav: [
      { text: '資料一覧', link: '/' },
      { text: '操作', link: '/user-guide' },
      { text: '導入', link: '/deployment' },
      { text: '運用', link: '/operations' },
      { text: 'vCommon', link: 'https://github.com/vehiclevisionjp/VehicleVision.Internal.vCommon' }
    ],
    sidebar: [
      { text: 'vFileCenter', items: [
        { text: '資料一覧と読む順番', link: '/' },
        { text: '共通基盤・改名の互換性', link: '/common-platform' }
      ] },
      { text: '利用者・アカウント管理', items: [
        { text: '操作ガイド', link: '/user-guide' },
        { text: 'CSVインポート', link: '/account-import' }
      ] },
      { text: '導入・運用', items: [
        { text: '初期設定・認証・配備', link: '/deployment' },
        { text: '拠点IP限定ID/PASS', link: '/local-password-access' },
        { text: 'Azure App Service・Blob', link: '/azure-storage' },
        { text: '運用・更新・復旧', link: '/operations' }
      ] },
      { text: '開発・構成', items: [
        { text: '開発・テスト・CI', link: '/development' },
        { text: 'ローカルLinux QA', link: '/container-qa' },
        { text: '改名・共通化の検証', link: '/validation-2026-11-10' },
        { text: '構成と権限・データ', link: '/architecture' },
        { text: 'Coresの整理', link: '/cores' },
        { text: '著作権とライセンス', link: '/licensing' }
      ] }
    ],
    search: { provider: 'local' },
    outline: { label: 'このページ', level: [2, 3] },
    docFooter: { prev: '前のページ', next: '次のページ' },
    lastUpdated: { text: '最終更新' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/vehiclevisionjp/VehicleVision.Internal.vFileCenter' }],
    footer: { message: 'VehicleVision 社内限定ドキュメント', copyright: '株式会社ピー・エム・シー ITソリューション事業部' }
  }
})
