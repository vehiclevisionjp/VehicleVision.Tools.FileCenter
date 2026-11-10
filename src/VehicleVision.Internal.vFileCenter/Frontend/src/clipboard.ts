import UIkit from 'uikit';

function copyWithSelection(target: HTMLTextAreaElement): void {
  const active = document.activeElement;
  const start = target.selectionStart;
  const end = target.selectionEnd;
  target.focus();
  target.select();
  try {
    if (!document.execCommand('copy')) throw new Error('Copy failed');
  } finally {
    target.setSelectionRange(start, end);
    if (active instanceof HTMLElement) active.focus();
  }
}

export function initializeClipboard(): void {
  document
    .querySelectorAll<HTMLButtonElement>('[data-copy-target]')
    .forEach((button) => {
      button.addEventListener('click', async () => {
        const target = document.getElementById(button.dataset.copyTarget ?? '');
        if (!(target instanceof HTMLTextAreaElement)) return;
        const status = document.getElementById('action-status');
        button.disabled = true;
        try {
          try {
            if (!navigator.clipboard?.writeText)
              throw new Error('Clipboard unavailable');
            await navigator.clipboard.writeText(target.value);
          } catch {
            // HTTP intranet deployments and browsers denying clipboard access.
            copyWithSelection(target);
          }
          const message = 'クリップボードにコピーしました。';
          if (status) status.textContent = message;
          UIkit.notification({
            message,
            status: 'success',
            pos: 'top-right',
            timeout: 4000,
          });
        } catch {
          const message =
            'コピーできませんでした。本文を選択してコピーしてください。';
          if (status) status.textContent = message;
          UIkit.notification({
            message,
            status: 'danger',
            pos: 'top-right',
            timeout: 6000,
          });
          target.focus();
          target.select();
        } finally {
          button.disabled = false;
        }
      });
    });
}
