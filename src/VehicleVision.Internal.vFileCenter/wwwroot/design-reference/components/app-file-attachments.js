(() => {
  const initialized = new WeakSet();
  let sequence = 0;

  function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text) node.textContent = text;
    return node;
  }

  function fileSize(bytes) {
    if (bytes < 1024) return `${bytes} B`;
    const mb = bytes >= 1024 ** 2;
    const value = bytes / (mb ? 1024 ** 2 : 1024);
    return `${value.toLocaleString('ja-JP', { maximumFractionDigits: 1 })} ${mb ? 'MB' : 'KB'}`;
  }

  function enhance(input, { maxFiles = input.multiple ? Infinity : 1, maxBytes = Infinity } = {}) {
    if (initialized.has(input) || typeof DataTransfer !== 'function') return;
    initialized.add(input);
    const field = element('div', 'vv-file-attachments');
    const drop = element('div', 'vv-file-attachments-drop');
    const choose = element('button', 'vv-btn vv-btn-secondary', 'ファイルを選択');
    choose.type = 'button';
    choose.disabled = input.disabled;
    drop.append(choose, element('span', 'vv-file-attachments-guide', 'またはここにドラッグ＆ドロップ'));
    const limits = [Number.isFinite(maxFiles) && `最大${maxFiles}件`,
      Number.isFinite(maxBytes) && `合計${fileSize(maxBytes)}まで`].filter(Boolean);
    if (limits.length) {
      const hint = element('p', 'vv-file-attachments-hint', limits.join('・'));
      hint.id = `vv-file-attachments-limit-${++sequence}`;
      choose.setAttribute('aria-describedby', hint.id);
      drop.append(hint);
    }
    const list = element('ul', 'vv-file-attachments-list');
    list.setAttribute('aria-label', '追加するファイル');
    const error = element('p', 'vv-file-attachments-error');
    error.setAttribute('role', 'alert');
    const status = element('p', 'visually-hidden');
    status.setAttribute('role', 'status');
    field.append(drop, list, error, status);
    (input.closest('label') ?? input).after(field);
    input.hidden = true;

    const accepted = input.accept.toLowerCase().split(',').map(value => value.trim()).filter(Boolean);
    let files = [...input.files];
    let dispatching = false;

    function render() {
      list.replaceChildren();
      list.hidden = !files.length;
      status.textContent = files.length ? `${files.length}件のファイルを選択中` : '選択中のファイルはありません';
      files.forEach((file, index) => {
        const item = element('li', 'vv-file-attachments-item');
        const remove = element('button', 'vv-btn vv-btn-secondary vv-btn-sm', '取り除く');
        remove.type = 'button';
        remove.setAttribute('aria-label', `${file.name}を取り除く`);
        remove.addEventListener('click', () => {
          if (input.disabled) return;
          commit(files.filter((_, position) => position !== index), true);
          (list.children[Math.min(index, files.length - 1)]?.querySelector('button') ?? choose).focus();
        });
        item.append(element('span', 'vv-file-attachments-name', file.name),
          element('span', 'vv-file-attachments-size', fileSize(file.size)), remove);
        list.append(item);
      });
    }

    function commit(next, notify) {
      const transfer = new DataTransfer();
      next.forEach(file => transfer.items.add(file));
      input.files = transfer.files;
      files = next;
      if (notify) {
        dispatching = true;
        input.dispatchEvent(new Event('input', { bubbles: true }));
        input.dispatchEvent(new Event('change', { bubbles: true }));
        dispatching = false;
      }
      error.textContent = '';
      render();
    }

    function add(incoming, notify) {
      if (!incoming.length) { commit(files, false); return; }
      const candidates = input.multiple ? [...files, ...incoming] : incoming;
      const next = [...new Map(candidates.map(file =>
        [JSON.stringify([file.name, file.size, file.lastModified]), file])).values()];
      let message = '';
      if (next.length > maxFiles) message = `ファイルは${maxFiles}件まで選択できます。`;
      else if (next.reduce((total, file) => total + file.size, 0) > maxBytes) {
        message = `ファイルの合計サイズは${fileSize(maxBytes)}までです。`;
      } else if (accepted.length && incoming.some(file => !accepted.some(type => type.startsWith('.')
        ? file.name.toLowerCase().endsWith(type)
        : type.endsWith('/*') ? file.type.toLowerCase().startsWith(type.slice(0, -1)) : file.type.toLowerCase() === type))) {
        message = '選択できない形式のファイルが含まれています。';
      }
      if (message) {
        commit(files, false);
        error.textContent = message;
      } else commit(next, notify);
    }

    choose.addEventListener('click', () => { if (!input.disabled) input.click(); });
    input.addEventListener('invalid', event => {
      event.preventDefault();
      error.textContent = 'ファイルを選択してください。';
      choose.focus();
    });
    input.addEventListener('change', () => { if (!dispatching) add([...input.files], false); });
    input.form?.addEventListener('reset', event => {
      queueMicrotask(() => { if (!event.defaultPrevented) commit([], false); });
    });
    drop.addEventListener('dragover', event => {
      if (!event.dataTransfer.types.includes('Files')) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = input.disabled ? 'none' : 'copy';
      if (!input.disabled) drop.classList.add('is-dragging');
    });
    drop.addEventListener('dragleave', event => {
      if (!drop.contains(event.relatedTarget)) drop.classList.remove('is-dragging');
    });
    drop.addEventListener('drop', event => {
      if (!event.dataTransfer.types.includes('Files')) return;
      event.preventDefault();
      drop.classList.remove('is-dragging');
      if (!input.disabled) add([...event.dataTransfer.files], true);
    });
    render();
  }

  globalThis.vvFileAttachments = { enhance };
  for (const input of document.querySelectorAll('input[type=file][data-vv-file-attachments]')) {
    const { maxFiles, maxBytes } = input.dataset;
    enhance(input, { maxFiles: Number(maxFiles) || undefined, maxBytes: Number(maxBytes) || undefined });
  }
})();
