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

function step(anchor: string, title: string, description: string): TourStep {
  return {
    element: `[data-tour="${anchor}"]`,
    popover: { title, description },
  };
}

function guide(
  name: string,
): { modal?: string; steps: TourStep[] } | undefined {
  if (name === 'sites') {
    return {
      modal: '#create-site',
      steps: [
        step(
          'site-list',
          'サイト一覧',
          '自分のサイトと、共有されたサイトがここに並びます。サイトを開くと、その中のファイルやフォルダを確認できます。',
        ),
        step(
          'new-site',
          '新しいサイト',
          '別のメンバーとファイルやフォルダをまとめて共有するときは、新しいサイトを作ります。',
        ),
        step(
          'site-dialog-title',
          'サイト名を入力',
          'サイト名を入力して「作成する」を押すと、作成したサイトが開きます。ファイルを追加する前に、保存先と共有範囲を確認できます。',
        ),
      ],
    };
  }
  if (name === 'sharing') {
    return {
      steps: [
        step(
          'sharing-scope',
          'サイト全体の共有',
          '共有先の権限はサイト内のファイルとフォルダに引き継がれます。共有先が重なる人には、最も強い権限が適用されます。',
        ),
        step(
          'sharing-target',
          'ユーザーやグループを選ぶ',
          '共有先と権限を選び、「共有する・権限更新」を押すと、その相手の権限が反映されます。',
        ),
        step(
          'sharing-everyone',
          '全員に共有',
          '「全員に共有」は現在と今後の有効アカウントすべてに適用されます。必要な範囲と権限を確認してから選びます。',
        ),
        step(
          'sharing-guest',
          'ゲストのアップロード受付',
          '社外などからファイルを受け取る場合は受付リンクを発行できます。発行後はこの欄でリンクと有効期限を確認します。',
        ),
        step(
          'sharing-results',
          '反映された共有先を確認',
          '共有結果はこの表に表示されます。共有先と権限を照合し、不要になった共有は該当行から解除できます。',
        ),
      ],
    };
  }
  if (name !== 'files') return;

  const canEdit = !!document.querySelector('[data-tour="new-folder"]');
  return {
    modal: canEdit ? '#drive-upload' : undefined,
    steps: [
      step(
        'site-permission',
        'このサイトでできること',
        canEdit
          ? 'このサイトではファイルの閲覧に加え、追加や整理ができます。共同管理の権限がある場合は、共有先も変更できます。'
          : 'このサイトではファイルを閲覧・ダウンロードできます。追加や移動が必要な場合は、サイトの管理者に確認します。',
      ),
      step(
        'folder-path',
        '現在のフォルダを確認',
        'この階層表示で、今見ているフォルダの場所を確認できます。上の階層に戻るときは、該当する名前を開きます。',
      ),
      step(
        'open-folder',
        'フォルダを開く',
        'フォルダ名を開くと、その中の項目が表示されます。開いた後は階層表示で移動先を確認できます。',
      ),
      step(
        'new-folder',
        '保存先を作る',
        '現在の階層にフォルダを作成できます。作成後は一覧に名前が表示され、開いて保存先にできます。',
      ),
      step(
        'file-select',
        '操作する項目を選ぶ',
        '項目のチェックボックスで対象を選択します。選択を変えると、操作欄の件数と使えるボタンが変わります。',
      ),
      step(
        'file-actions',
        '選択件数と操作を確認',
        canEdit
          ? '未選択では対象を指定する操作が無効です。1件なら名前の変更、1件以上なら移動やダウンロードができます。移動後は移動先の一覧で項目を確認します。'
          : 'チェックを付けてダウンロードします。フォルダや複数項目は、まとめてZIPで取得できます。',
      ),
      step(
        'file-results',
        '一覧で項目を確認',
        canEdit
          ? 'フォルダ作成・アップロード・移動の後は、対象のフォルダを開き、項目名・更新日時・表示件数を確認します。'
          : '項目名・更新日時と、一覧の表示件数から、探しているファイルか確認します。',
      ),
      step(
        'site-sharing',
        'このサイトの共有を管理',
        '「共有」で、対象ユーザーやグループと現在の権限を確認できます。共有ダイアログから「使い方」も開けます。',
      ),
      step(
        'site-upload',
        'このフォルダにアップロード',
        'ファイルは今開いているフォルダに入ります。アップロードする前に、画面上部の階層表示で保存先を確認します。',
      ),
      step(
        'upload-dialog',
        'ファイルを選ぶ',
        'ファイルを選択またはドロップし、アップロードします。処理後はこのフォルダの一覧でファイル名を確認します。',
      ),
    ],
  };
}

function connectDialog(
  tour: Tour,
  trigger: TourStep,
  dialog: TourStep,
  selector: string,
) {
  const modal = UIkit.modal(selector);
  let active = false;
  let advancing = false;
  let opened: Promise<unknown> = Promise.resolve();
  let closed: Promise<unknown> = Promise.resolve();

  function show() {
    if (!active) {
      active = true;
      opened = closed.then(() => {
        if (active) return modal.show();
      });
    }
    return opened;
  }

  function hide() {
    if (!active) return closed;
    active = false;
    closed = opened
      .catch(() => {})
      .then(() => modal.hide())
      .catch(() => {});
    return closed;
  }

  trigger.popover.onNextClick = () => {
    const opening = show();
    const index = tour.getActiveIndex();
    void opening
      .then(() => {
        if (!active || opened !== opening || tour.getActiveIndex() !== index)
          return;
        advancing = true;
        tour.moveNext();
        advancing = false;
      })
      .catch(() => {
        if (active) tour.destroy();
      });
  };
  trigger.onDeselected = () => {
    if (!advancing) void hide();
  };
  dialog.onHighlightStarted = () => {
    void show()
      .then(() => {
        if (!active) return;
        tour.refresh();
        tour.getState().popover?.nextButton.focus();
      })
      .catch(() => {
        if (active) tour.destroy();
      });
  };
  dialog.onDeselected = () => {
    void hide();
  };
  return hide;
}

export function initializeExplorerTour(): void {
  let loaded: ReturnType<typeof loadDriver> | undefined;
  let running = false;
  document
    .querySelectorAll<HTMLButtonElement>('[data-tour-start]')
    .forEach((start) => {
      const dialog = start.closest('#drive-sharing');
      if (!dialog) document.querySelector('.app-header-tools')?.prepend(start);
      start.hidden = false;
      start.addEventListener('click', async () => {
        if (running) return;
        const definition = guide(start.dataset.tourStart ?? '');
        if (!definition) return;
        const steps = definition.steps.filter(({ element }) =>
          document.querySelector(element),
        );
        if (!steps.length) return;
        const containingDialog = start.closest('#drive-sharing');
        const status =
          containingDialog?.querySelector('[data-tour-status]') ??
          document.getElementById('action-status');
        running = true;
        start.disabled = true;
        if (status) status.textContent = '';
        try {
          loaded ??= loadDriver();
          const driver = await loaded;
          if (!start.getClientRects().length) {
            running = false;
            start.disabled = false;
            return;
          }

          let closeOwnedDialog: (() => Promise<unknown>) | undefined;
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
            steps,
            onDestroyed: () => {
              containingDialog?.removeEventListener('hidden', closeAfterDialog);
              void Promise.resolve(closeOwnedDialog?.()).finally(() => {
                running = false;
                start.disabled = false;
                if (start.getClientRects().length)
                  start.focus({ preventScroll: true });
              });
            },
          });
          const closeAfterDialog = () => tour.destroy();

          // The two final steps of these guides explain the trigger and its dialog.
          const trigger = steps.at(-2);
          const dialog = steps.at(-1);
          if (
            definition.modal &&
            trigger &&
            dialog &&
            document
              .querySelector(definition.modal)
              ?.querySelector(dialog.element)
          ) {
            closeOwnedDialog = connectDialog(
              tour,
              trigger,
              dialog,
              definition.modal,
            );
          }
          containingDialog?.addEventListener('hidden', closeAfterDialog, {
            once: true,
          });
          tour.drive();
        } catch {
          loaded = undefined;
          running = false;
          start.disabled = false;
          if (status)
            status.textContent =
              '操作ガイドを読み込めませんでした。もう一度お試しください。';
        }
      });
    });
}
