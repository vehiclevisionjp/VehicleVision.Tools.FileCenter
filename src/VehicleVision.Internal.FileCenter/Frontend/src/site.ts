import UIkit from 'uikit';
import Icons from 'uikit/dist/js/uikit-icons';
UIkit.use(Icons);
import Prism from 'prismjs';
import 'prismjs/components/prism-json';
import { initializeClipboard } from './clipboard';
import { initializeForms, resetForms } from './forms';

initializeClipboard();
initializeForms();
Prism.highlightAll();

document.querySelectorAll<HTMLButtonElement>('[data-nav-toggle]').forEach(button => {
  button.addEventListener('click', () => {
    const menu = document.getElementById(button.getAttribute('aria-controls') ?? '');
    if (!menu) return;
    const expanded = button.getAttribute('aria-expanded') !== 'true';
    button.setAttribute('aria-expanded', String(expanded));
    button.classList.toggle('is-open', expanded);
    menu.classList.toggle('is-open', expanded);
  });
});

window.addEventListener('pageshow', resetForms);
