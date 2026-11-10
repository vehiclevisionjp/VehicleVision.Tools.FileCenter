// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

export function initializeDrive(): void {
  document.addEventListener(
    'submit',
    (event) => {
      if (!(event.target instanceof HTMLFormElement)) return;
      const button = (event as SubmitEvent).submitter;
      const message =
        (button instanceof HTMLElement ? button.dataset.confirm : undefined) ??
        event.target.dataset.confirmSubmit;
      if (message && !window.confirm(message)) event.preventDefault();
    },
    true,
  );

  document
    .querySelectorAll<HTMLElement>('[data-drive-explorer]')
    .forEach((root) => {
      const inputs = Array.from(
        root.querySelectorAll<HTMLInputElement>('[data-drive-select]'),
      );
      const all = root.querySelector<HTMLInputElement>('[data-select-all]');
      let anchor: number | null = null;
      const update = () => {
        const selected = inputs.filter((input) => input.checked);
        if (all) {
          all.checked = inputs.length > 0 && selected.length === inputs.length;
          all.indeterminate =
            selected.length > 0 && selected.length < inputs.length;
        }
        root
          .querySelectorAll<HTMLElement>('[data-selection-count]')
          .forEach((label) => {
            label.textContent = `${selected.length}件選択`;
          });
        root
          .querySelectorAll<HTMLButtonElement>(
            '[data-selection-min], [data-selection-exact]',
          )
          .forEach((button) => {
            button.disabled = button.dataset.selectionExact
              ? selected.length !== Number(button.dataset.selectionExact)
              : selected.length < Number(button.dataset.selectionMin);
          });
        inputs.forEach((input) =>
          input
            .closest('[data-drive-row]')
            ?.classList.toggle('is-selected', input.checked),
        );
        document
          .querySelectorAll<HTMLFormElement>('[data-selection-target]')
          .forEach((form) => {
            form
              .querySelectorAll('[data-generated-selection]')
              .forEach((input) => input.remove());
            selected.forEach((input) => {
              const hidden = document.createElement('input');
              hidden.type = 'hidden';
              hidden.name = 'ids';
              hidden.value = input.value;
              hidden.dataset.generatedSelection = 'true';
              form.append(hidden);
            });
            const node = form.querySelector<HTMLInputElement>(
              '[data-selected-node]',
            );
            const name = form.querySelector<HTMLInputElement>(
              '[data-selected-name]',
            );
            if (node)
              node.value = selected.length === 1 ? selected[0]!.value : '';
            if (name)
              name.value =
                selected.length === 1
                  ? (selected[0]!.closest<HTMLElement>('[data-drive-row]')
                      ?.dataset.nodeName ?? '')
                  : '';
          });
      };
      inputs.forEach((input, index) => {
        input.addEventListener('click', (event) => {
          if (event.shiftKey && anchor !== null) {
            const start = Math.min(anchor, index);
            const end = Math.max(anchor, index);
            inputs.slice(start, end + 1).forEach((item) => {
              item.checked = input.checked;
            });
          }
          anchor = index;
          update();
        });
        input
          .closest('[data-drive-row]')
          ?.addEventListener('click', (event) => {
            if (
              (event.target as HTMLElement).closest('a, button, input, label')
            )
              return;
            input.checked = !input.checked;
            anchor = index;
            update();
          });
      });
      all?.addEventListener('change', () => {
        inputs.forEach((input) => {
          input.checked = all.checked;
        });
        update();
      });
      root.addEventListener('keydown', (event) => {
        if (
          (event.target as HTMLElement).closest(
            'input:not([type="checkbox"]), textarea, select',
          )
        )
          return;
        if (
          (event.ctrlKey || event.metaKey) &&
          event.key.toLowerCase() === 'a'
        ) {
          event.preventDefault();
          inputs.forEach((input) => {
            input.checked = true;
          });
          update();
        } else if (event.key === 'Escape') {
          inputs.forEach((input) => {
            input.checked = false;
          });
          update();
        }
      });
      update();
    });

  document
    .querySelectorAll<HTMLInputElement>('[data-drive-files]')
    .forEach((input) => {
      const zone = input.closest<HTMLElement>('[data-drive-drop-zone]');
      const label = zone?.querySelector<HTMLElement>('[data-drive-file-label]');
      input.addEventListener('change', () => {
        if (label) {
          const files = Array.from(input.files ?? []);
          label.textContent = files.length
            ? `${files.length}件: ${files.map((file) => file.name).join(', ')}`
            : 'ファイルが選択されていません。';
        }
      });
      zone?.addEventListener('dragover', (event) => {
        event.preventDefault();
        zone.classList.add('is-dragging');
      });
      zone?.addEventListener('dragleave', () =>
        zone.classList.remove('is-dragging'),
      );
      zone?.addEventListener('drop', (event) => {
        event.preventDefault();
        zone.classList.remove('is-dragging');
        if (!event.dataTransfer?.files.length) return;
        input.files = event.dataTransfer.files;
        input.dispatchEvent(new Event('change', { bubbles: true }));
      });
    });
}
