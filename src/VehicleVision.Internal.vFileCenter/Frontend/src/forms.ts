function updateFileInput(input: HTMLInputElement): void {
  const files = Array.from(input.files ?? []);
  const label = input
    .closest('[data-upload-row]')
    ?.querySelector<HTMLElement>('[data-file-name]');
  if (label) {
    label.textContent = files.length
      ? `${files.length} 個のファイル: ${files.map((file) => file.name).join(', ')}`
      : 'ファイルが選択されていません。';
    label.classList.toggle('uk-text-bold', files.length > 0);
  }
  const row = input.closest<HTMLElement>('[data-upload-row]');
  const directory = row?.querySelector<HTMLElement>('[data-upload-directory]');
  if (directory) directory.hidden = files.length === 0;
  if (
    files.length &&
    row?.nextElementSibling instanceof HTMLElement &&
    row.nextElementSibling.matches('[data-upload-row]')
  ) {
    row.nextElementSibling.hidden = false;
  }
}

export function resetForms(): void {
  document
    .querySelectorAll<HTMLFormElement>('form[data-submit-once]')
    .forEach((form) => {
      delete form.dataset.submitting;
      form.removeAttribute('aria-busy');
      form
        .querySelectorAll<HTMLElement>('[data-submit-button]')
        .forEach((button) => {
          button.classList.remove('is-submitting');
          button.removeAttribute('aria-disabled');
          const label = button.querySelector<HTMLElement>(
            '[data-submit-progress]',
          );
          if (label?.dataset.submitIdle !== undefined) {
            label.textContent = label.dataset.submitIdle;
            delete label.dataset.submitIdle;
            if (button instanceof HTMLButtonElement) button.disabled = false;
          }
        });
    });
  document
    .querySelectorAll<HTMLInputElement>('[data-upload-input]')
    .forEach(updateFileInput);
}

export function initializeForms(): void {
  document
    .querySelectorAll<HTMLInputElement>('[data-upload-input]')
    .forEach((input) => {
      input.addEventListener('change', () => updateFileInput(input));
    });
  document
    .querySelectorAll<HTMLFormElement>('form[data-submit-once]')
    .forEach((form) => {
      form.addEventListener('submit', (event) => {
        if (form.dataset.submitting === 'true') {
          event.preventDefault();
          return;
        }
        if (event.defaultPrevented || !form.checkValidity()) return;
        form.dataset.submitting = 'true';
        form.setAttribute('aria-busy', 'true');
        form
          .querySelectorAll<HTMLElement>('[data-submit-button]')
          .forEach((button) => {
            button.classList.add('is-submitting');
            // Keep submitter values in the POST, while blocking repeated submits above.
            button.setAttribute('aria-disabled', 'true');
            const label = button.querySelector<HTMLElement>(
              '[data-submit-progress]',
            );
            if (label?.dataset.submitProgress) {
              label.dataset.submitIdle = label.textContent ?? '';
              label.textContent = label.dataset.submitProgress;
              if (button instanceof HTMLButtonElement) button.disabled = true;
            }
          });
      });
    });
  resetForms();
}
