import UIkit from 'uikit';
import { initializeDrive } from './drive';
import Icons from 'uikit/dist/js/uikit-icons';
import Prism from 'prismjs';
import 'prismjs/components/prism-json';
import { initializeClipboard } from './clipboard';
import { initializeForms, resetForms } from './forms';

UIkit.use(Icons);

initializeClipboard();
initializeForms();
initializeDrive();
Prism.highlightAll();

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
