import { initializePasskeys } from './passkeys';
import UIkit from 'uikit';
import { initializeDrive } from './drive';
import { initializeExplorerTour } from './explorer-tour';
import Prism from 'prismjs';
import 'prismjs/components/prism-json';
import { initializeClipboard } from './clipboard';
import { initializeForms, resetForms } from './forms';

initializeClipboard();
initializeForms();
initializeDrive();
initializeExplorerTour();
initializePasskeys();
Prism.highlightAll();

const sharing = document.querySelector<HTMLElement>(
  '[data-drive-sharing-return]',
);
const sharingReturn = sharing?.dataset.driveSharingReturn;
if (sharing && sharingReturn) {
  sharing.addEventListener(
    'hidden',
    () => {
      // UIkit releases the background focus trap during the hidden event.
      queueMicrotask(() => {
        history.replaceState(history.state, '', sharingReturn);
        document
          .getElementById('drive-share-trigger')
          ?.focus({ preventScroll: true });
      });
    },
    { once: true },
  );
  void UIkit.modal(sharing).show();
}

document
  .querySelectorAll<HTMLButtonElement>('[data-nav-toggle]')
  .forEach((button) => {
    button.addEventListener('click', () => {
      const menu = document.getElementById(
        button.getAttribute('aria-controls') ?? '',
      );
      if (!menu) return;
      const expanded = button.getAttribute('aria-expanded') !== 'true';
      button.setAttribute('aria-expanded', String(expanded));
      button.classList.toggle('is-open', expanded);
      menu.classList.toggle('is-open', expanded);
    });
  });

document.addEventListener('keydown', (event) => {
  if (event.key !== 'Escape') return;
  document
    .querySelectorAll<HTMLButtonElement>(
      '[data-nav-toggle][aria-expanded="true"]',
    )
    .forEach((button) => {
      button.click();
      button.focus();
    });
});

window.addEventListener('pageshow', resetForms);
