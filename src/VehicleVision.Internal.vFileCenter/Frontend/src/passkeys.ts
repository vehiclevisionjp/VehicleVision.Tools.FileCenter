// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
// Browser transport only; all cryptography and application policy are verified server-side.
type OptionsReply = { options: string; ticket: string };
type Reply = { redirect?: string; grant?: string };
export function initializePasskeys(): void {
  const supported =
    window.isSecureContext &&
    typeof PublicKeyCredential !== 'undefined' &&
    typeof PublicKeyCredential.parseRequestOptionsFromJSON === 'function' &&
    typeof PublicKeyCredential.parseCreationOptionsFromJSON === 'function';
  const status = (form: HTMLFormElement, message: string): void => {
    const node = form.querySelector<HTMLElement>('[data-passkey-status]');
    if (node) node.textContent = message;
  };
  const data = (values: Record<string, string>): FormData => {
    const body = new FormData();
    Object.entries(values).forEach(([key, value]) => body.set(key, value));
    return body;
  };
  const get = (body: FormData, key: string): string =>
    String(body.get(key) ?? '');
  const endpoint = (form: HTMLFormElement, key: string): string => {
    const url = form.dataset[key];
    if (!url) throw new Error('再読み込みしてやり直してください。');
    return url;
  };
  const post = async <T>(
    form: HTMLFormElement,
    url: string,
    body: FormData,
  ): Promise<T> => {
    const token = form.querySelector<HTMLInputElement>(
      '[name="__RequestVerificationToken"]',
    );
    if (!token) throw new Error('再読み込みしてやり直してください。');
    body.set('__RequestVerificationToken', token.value);
    const response = await fetch(url, {
      method: 'POST',
      body,
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
      redirect: 'error',
    });
    if (!response.ok)
      throw new Error(
        '認証できませんでした。入力・二要素認証・有効期間を確認し、最初からやり直してください。',
      );
    return (await response.json()) as T;
  };
  const navigate = (value: string | undefined): void => {
    if (!value) throw new Error('認証をやり直してください。');
    const url = new URL(value, window.location.href);
    if (url.origin !== window.location.origin)
      throw new Error('移動先が正しくありません。');
    window.location.assign(url.href);
  };
  const assertion = async (options: OptionsReply): Promise<string> => {
    const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(
      JSON.parse(options.options),
    );
    const result = await navigator.credentials.get({ publicKey });
    if (!(result instanceof PublicKeyCredential))
      throw new Error('パスキーによる本人確認を中止しました。');
    return JSON.stringify(result.toJSON());
  };
  const register = async (
    form: HTMLFormElement,
    grant: string,
    name: string,
  ): Promise<void> => {
    if (!name.trim()) throw new Error('登録名を入力してください。');
    const options = await post<OptionsReply>(
      form,
      endpoint(form, 'registrationOptions'),
      data({ grant }),
    );
    const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON(
      JSON.parse(options.options),
    );
    const result = await navigator.credentials.create({ publicKey });
    if (!(result instanceof PublicKeyCredential))
      throw new Error('パスキーの登録を中止しました。');
    const reply = await post<Reply>(
      form,
      endpoint(form, 'registrationComplete'),
      data({
        ticket: options.ticket,
        credentialJson: JSON.stringify(result.toJSON()),
        name,
      }),
    );
    navigate(reply.redirect);
  };
  const busy = async (
    form: HTMLFormElement,
    action: () => Promise<void>,
  ): Promise<void> => {
    if (form.getAttribute('aria-busy') === 'true' || !form.reportValidity())
      return;
    form.setAttribute('aria-busy', 'true');
    const buttons = [...form.querySelectorAll<HTMLButtonElement>('button')];
    buttons.forEach((button) => {
      button.disabled = true;
    });
    status(form, '端末の案内に従って本人確認してください。');
    try {
      await action();
    } catch (error) {
      status(
        form,
        error instanceof DOMException && error.name === 'NotAllowedError'
          ? 'パスキーの操作が中止されたか、時間切れになりました。もう一度お試しください。'
          : error instanceof Error
            ? error.message
            : '認証をやり直してください。',
      );
    } finally {
      form
        .querySelectorAll<HTMLInputElement>('[name="password"], [name="code"]')
        .forEach((input) => {
          input.value = '';
        });
      buttons.forEach((button) => {
        button.disabled = false;
      });
      form.removeAttribute('aria-busy');
    }
  };
  document
    .querySelectorAll<HTMLFormElement>(
      '[data-passkey-login], [data-passkey-manage], [data-passkey-register]',
    )
    .forEach((form) => {
      if (!supported) {
        status(
          form,
          'このブラウザーではパスキーを利用できません。対応ブラウザーの HTTPS 接続で開いてください。',
        );
        return;
      }
      form
        .querySelectorAll<HTMLButtonElement>(
          '[data-passkey-login-button], [data-passkey-fresh], [data-passkey-create]',
        )
        .forEach((button) => {
          button.hidden = false;
        });
      if (form.hasAttribute('data-passkey-login')) {
        const login = (): void => {
          void busy(form, async () => {
            const options = await post<OptionsReply>(
              form,
              endpoint(form, 'options'),
              new FormData(form),
            );
            const credentialJson = await assertion(options);
            const result = await post<Reply>(
              form,
              endpoint(form, 'complete'),
              data({ ticket: options.ticket, credentialJson }),
            );
            navigate(result.redirect);
          });
        };
        form.addEventListener('submit', (event) => {
          event.preventDefault();
          login();
        });
        form
          .querySelector('[data-passkey-login-button]')
          ?.addEventListener('click', login);
      } else if (form.hasAttribute('data-passkey-register')) {
        form.addEventListener('submit', (event) => {
          event.preventDefault();
        });
        form
          .querySelector('[data-passkey-create]')
          ?.addEventListener('click', () => {
            void busy(form, () =>
              register(
                form,
                get(new FormData(form), 'grant'),
                get(new FormData(form), 'name'),
              ),
            );
          });
      } else {
        const complete = async (
          grant: string,
          body: FormData,
        ): Promise<void> => {
          if (get(body, 'operation') === 'add') {
            await register(form, grant, get(body, 'name'));
            return;
          }
          const submitted = document.createElement('form');
          submitted.method = 'post';
          submitted.action = endpoint(form, 'change');
          data({
            grant,
            operation: get(body, 'operation'),
            target: get(body, 'target'),
            name: get(body, 'name'),
            __RequestVerificationToken: get(body, '__RequestVerificationToken'),
          }).forEach((value, key) => {
            const input = document.createElement('input');
            input.type = 'hidden';
            input.name = key;
            input.value = String(value);
            submitted.append(input);
          });
          document.body.append(submitted);
          submitted.submit();
        };
        const snapshot = (): FormData => {
          const body = new FormData(form);
          if (get(body, 'operation') === 'add') body.set('target', '');
          return body;
        };
        form.addEventListener('submit', (event) => {
          event.preventDefault();
          void busy(form, async () => {
            const body = snapshot();
            const result = await post<Reply>(form, form.action, body);
            if (!result.grant)
              throw new Error('本人確認をやり直してください。');
            await complete(result.grant, body);
          });
        });
        form
          .querySelector('[data-passkey-fresh]')
          ?.addEventListener('click', () => {
            void busy(form, async () => {
              const body = snapshot();
              const options = await post<OptionsReply>(
                form,
                endpoint(form, 'freshOptions'),
                data({
                  operation: get(body, 'operation'),
                  target: get(body, 'target'),
                }),
              );
              const credentialJson = await assertion(options);
              const result = await post<Reply>(
                form,
                endpoint(form, 'freshComplete'),
                data({
                  ticket: options.ticket,
                  credentialJson,
                  code: get(body, 'code'),
                  recovery: get(body, 'recovery'),
                }),
              );
              if (!result.grant)
                throw new Error('本人確認をやり直してください。');
              await complete(result.grant, body);
            });
          });
      }
    });
}
