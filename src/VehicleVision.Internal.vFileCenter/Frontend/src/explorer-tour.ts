import UIkit from 'uikit';

type TourStep = {
  element: string;
  popover: { title: string; description: string; onNextClick?: () => void };
  onHighlightStarted?: () => void;
  onDeselected?: () => void;
};

type Tour = {
  drive: () => void;
  destroy: () => void;
  getActiveIndex: () => number | undefined;
  moveNext: () => void;
  refresh: () => void;
  getState: () => { popover?: { nextButton: HTMLButtonElement } };
};

type DriverWindow = Window & {
  driver?: {
    js: {
      driver: (options: {
        steps: TourStep[];
        animate: boolean;
        disableActiveInteraction: boolean;
        showProgress: boolean;
        progressText: string;
        nextBtnText: string;
        prevBtnText: string;
        doneBtnText: string;
        closeBtnLabel: string;
        popoverClass: string;
        onDestroyed: () => void;
      }) => Tour;
    };
  };
};

const cdn = 'https://cdn.jsdelivr.net/npm/driver.js@1.14.0/dist';

async function loadDriver() {
  const css = document.createElement('link');
  css.rel = 'stylesheet';
  css.href = `${cdn}/driver.css`;
  css.integrity =
    'sha384-BJfO5/tOobs3YQKlK7AV19ilZxd21Hf8EaBcHREEzsJqlntNPqPWP27BSUqHQ45G';
  css.crossOrigin = 'anonymous';
  const js = document.createElement('script');
  js.src = `${cdn}/driver.js.iife.js`;
  js.integrity =
    'sha384-0fSBYDd+zN+yo/szH/rAT0tN30dPGCDcfyS9XXEQtz/tXLMqBh/ewu0KDMlZQKjQ';
  js.crossOrigin = 'anonymous';

  try {
    await Promise.all(
      [css, js].map(
        (asset) =>
          new Promise<void>((resolve, reject) => {
            asset.addEventListener('load', () => resolve(), { once: true });
            asset.addEventListener(
              'error',
              () => reject(new Error('Tour asset unavailable')),
              { once: true },
            );
            document.head.append(asset);
          }),
      ),
    );
    const driver = (window as DriverWindow).driver?.js.driver;
    if (!driver) throw new Error('Driver.js unavailable');
    return driver;
  } catch (error) {
    css.remove();
    js.remove();
    throw error;
  }
}

export function initializeExplorerTour(): void {
  const start = document.querySelector<HTMLButtonElement>('[data-tour-start]');
  const modalElement = document.getElementById('create-site');
  if (!start || !modalElement) return;

  const status = document.getElementById('action-status');
  let loaded: ReturnType<typeof loadDriver> | undefined;
  start.hidden = false;
  start.addEventListener('click', async () => {
    if (status) status.textContent = '';
    start.disabled = true;
    try {
      loaded ??= loadDriver();
      const driver = await loaded;
      const modal = UIkit.modal('#create-site');
      let modalActive = false;
      let movingToModal = false;
      let opened: Promise<unknown> = Promise.resolve();
      let closed: Promise<unknown> = Promise.resolve();
      const showModal = () => {
        if (!modalActive) {
          modalActive = true;
          opened = closed.then(() => {
            if (modalActive) return modal.show();
          });
        }
        return opened;
      };
      const closeModal = () => {
        if (!modalActive) return closed;
        modalActive = false;
        closed = opened
          .catch(() => {})
          .then(() => modal.hide())
          .catch(() => {});
        return closed;
      };
      const tour = driver({
        showProgress: true,
        progressText: '{{current}} / {{total}}',
        nextBtnText: '次へ',
        prevBtnText: '戻る',
        doneBtnText: '完了',
        closeBtnLabel: '閉じる',
        popoverClass: 'vfc-explorer-tour',
        animate: false,
        disableActiveInteraction: true,
        steps: [
          {
            element: '[data-tour="site-list"]',
            popover: {
              title: 'サイト一覧',
              description:
                '自分のサイトと、共有されたサイトがここに並びます。サイトを開くとファイルやフォルダを確認できます。',
            },
          },
          {
            element: '[data-tour="new-site"]',
            popover: {
              title: '新しいサイト',
              description:
                'ファイルやフォルダをまとめて共有する単位がサイトです。ここから新しいサイトを作成できます。',
              onNextClick: () => {
                const opening = showModal();
                const currentStep = tour.getActiveIndex();
                void opening
                  .then(() => {
                    if (!modalActive || opened !== opening) return;
                    if (tour.getActiveIndex() !== currentStep) return;
                    movingToModal = true;
                    tour.moveNext();
                    movingToModal = false;
                  })
                  .catch(() => {
                    if (modalActive) tour.destroy();
                  });
              },
            },
            onDeselected: () => {
              if (!movingToModal) void closeModal();
            },
          },
          {
            element: '[data-tour="site-dialog-title"]',
            popover: {
              title: 'サイト名を入力',
              description:
                '実際にサイトを作るときは、サイト名を入力して「作成する」を押します。',
            },
            onHighlightStarted: () => {
              void showModal()
                .then(() => {
                  if (!modalActive) return;
                  tour.refresh();
                  tour.getState().popover?.nextButton.focus();
                })
                .catch(() => {
                  if (modalActive) tour.destroy();
                });
            },
            onDeselected: () => {
              void closeModal();
            },
          },
        ],
        onDestroyed: () => {
          void closeModal().finally(() => {
            start.disabled = false;
            start.focus({ preventScroll: true });
          });
        },
      });
      tour.drive();
    } catch {
      loaded = undefined;
      start.disabled = false;
      if (status)
        status.textContent =
          '使い方を読み込めませんでした。もう一度お試しください。';
    }
  });
}
