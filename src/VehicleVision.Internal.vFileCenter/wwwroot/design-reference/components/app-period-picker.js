(() => {
    if (!('showPopover' in HTMLElement.prototype)) return;

    const weekdays = ['月', '火', '水', '木', '金', '土', '日'];
    const todayParts = new Intl.DateTimeFormat('en-CA', {
        timeZone: 'Asia/Tokyo', year: 'numeric', month: '2-digit', day: '2-digit'
    }).formatToParts(new Date());
    const { year: todayYear, month: todayMonth, day: todayDay } = Object.fromEntries(todayParts.map(({ type, value }) => [type, value]));
    const today = [todayYear, todayMonth, todayDay].join('-');
    const part = number => String(number).padStart(2, '0');
    function utcDate(year, month, day = 1) {
        const date = new Date(0);
        date.setUTCFullYear(year, month, day);
        return date;
    }
    const valueOf = (date, monthly) => `${String(date.getUTCFullYear()).padStart(4, '0')}-${part(date.getUTCMonth() + 1)}${monthly ? '' : '-' + part(date.getUTCDate())}`;
    const dateOf = value => new Date(value.length === 7 ? value + '-01T00:00:00Z' : value + 'T00:00:00Z');

    for (const input of document.querySelectorAll('input[data-vv-period-picker][type="date"], input[data-vv-period-picker][type="month"]')) {
        if (!input.id || input.disabled || input.readOnly) continue;
        const monthly = input.getAttribute('type') === 'month';
        const min = input.min || (monthly ? '0001-01' : '0001-01-01');
        const max = input.max || (monthly ? '9999-12' : '9999-12-31');
        const minimumYear = Number(min.slice(0, 4));
        const maximumYear = Number(max.slice(0, 4));
        const current = monthly ? today.slice(0, 7) : today;
        const clamp = value => value < min ? min : value > max ? max : value;
        const label = input.labels?.[0]?.textContent.trim() || (monthly ? '月' : '日付');
        const wrapper = document.createElement('span');
        input.before(wrapper);
        wrapper.append(input);
        wrapper.classList.add('vv-period-field');

        const trigger = document.createElement('button');
        trigger.type = 'button';
        trigger.className = 'vv-period-trigger';
        trigger.setAttribute('aria-label', label + 'をカレンダーで選択');
        trigger.setAttribute('aria-haspopup', 'dialog');
        trigger.innerHTML = '<span class="material-symbols-rounded" aria-hidden="true">calendar_month</span>';

        const picker = document.createElement('div');
        picker.id = input.id + '-calendar';
        picker.className = 'vv-period-picker vv-card';
        picker.classList.toggle('vv-period-picker-month', monthly);
        picker.setAttribute('popover', 'auto');
        picker.setAttribute('role', 'dialog');
        picker.setAttribute('aria-label', label + 'のカレンダー');
        trigger.setAttribute('popovertarget', picker.id);
        picker.innerHTML = `
            <div class="vv-period-header">
                <button type="button" class="vv-icon-btn" data-step="-1" aria-label="${monthly ? '前年' : '前月'}"><span class="material-symbols-rounded" aria-hidden="true">chevron_left</span></button>
                <div class="vv-period-heading">
                    <input class="vv-input" type="number" min="${minimumYear}" max="${maximumYear}" aria-label="年">
                    <span aria-hidden="true">年</span>
                    ${monthly ? '' : '<span data-month></span>'}
                </div>
                <button type="button" class="vv-icon-btn" data-step="1" aria-label="${monthly ? '翌年' : '翌月'}"><span class="material-symbols-rounded" aria-hidden="true">chevron_right</span></button>
            </div>
            <div class="vv-period-grid" role="group" aria-label="${monthly ? '月' : '日'}"></div>
            <div class="vv-period-footer">
                <button type="button" class="vv-btn vv-btn-secondary vv-btn-sm" data-current>${monthly ? '今月' : '今日'}</button>
            </div>`;
        wrapper.append(trigger);
        (input.closest('dialog') ?? document.body).append(picker);

        const previous = picker.querySelector('[data-step="-1"]');
        const next = picker.querySelector('[data-step="1"]');
        const yearField = picker.querySelector('input');
        const monthLabel = picker.querySelector('[data-month]');
        const grid = picker.querySelector('.vv-period-grid');
        const currentButton = picker.querySelector('[data-current]');
        currentButton.disabled = current < min || current > max;

        let year, month;
        const accessibleDate = date => `${date.getUTCFullYear()}年${date.getUTCMonth() + 1}月${monthly ? '' : date.getUTCDate() + '日'}`;

        function position() {
            if (!picker.matches(':popover-open')) return;
            const rect = wrapper.getBoundingClientRect();
            const width = picker.offsetWidth, height = picker.offsetHeight;
            const edge = 8;
            const roomBelow = innerHeight - rect.bottom;
            const idealTop = roomBelow >= height + edge || rect.top < height + edge
                ? rect.bottom + edge : rect.top - height - edge;
            picker.style.top = Math.max(edge, Math.min(idealTop, innerHeight - height - edge)) + 'px';
            picker.style.left = Math.max(edge, Math.min(rect.left, innerWidth - width - edge)) + 'px';
        }

        function navigate(value, focus = false) {
            const date = dateOf(clamp(value));
            year = date.getUTCFullYear();
            month = date.getUTCMonth();
            draw(clamp(value));
            if (focus) grid.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
            position();
        }

        function draw(activeValue) {
            yearField.value = String(year);
            if (monthLabel) monthLabel.textContent = (month + 1) + '月';
            previous.disabled = monthly ? year <= minimumYear : year * 12 + month <= minimumYear * 12 + Number(min.slice(5, 7)) - 1;
            next.disabled = monthly ? year >= maximumYear : year * 12 + month >= maximumYear * 12 + Number(max.slice(5, 7)) - 1;
            const cells = document.createDocumentFragment();
            const blank = () => {
                const placeholder = document.createElement('span');
                placeholder.setAttribute('aria-hidden', 'true');
                cells.append(placeholder);
            };

            function choice(date, text) {
                const value = valueOf(date, monthly);
                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'vv-period-choice';
                button.dataset.value = value;
                button.textContent = text;
                button.setAttribute('aria-label', accessibleDate(date));
                button.setAttribute('aria-pressed', String(value === input.value));
                if (value === current) button.setAttribute('aria-current', monthly ? 'true' : 'date');
                button.disabled = value < min || value > max;
                button.tabIndex = value === activeValue && !button.disabled ? 0 : -1;
                cells.append(button);
            }

            if (monthly) {
                for (let index = 0; index < 12; index++) choice(utcDate(year, index), (index + 1) + '月');
            } else {
                for (const day of weekdays) {
                    const heading = document.createElement('span');
                    heading.className = 'vv-period-weekday';
                    heading.setAttribute('aria-hidden', 'true');
                    heading.textContent = day;
                    cells.append(heading);
                }
                const offset = (utcDate(year, month).getUTCDay() + 6) % 7;
                const days = utcDate(year, month + 1, 0).getUTCDate();
                for (let cell = 0; cell < 42; cell++) {
                    const day = cell - offset + 1;
                    if (day < 1 || day > days) blank();
                    else choice(utcDate(year, month, day), String(day));
                }
            }
            grid.replaceChildren(cells);
        }

        function select(value) {
            input.value = value;
            input.dispatchEvent(new Event('input', { bubbles: true }));
            input.dispatchEvent(new Event('change', { bubbles: true }));
            picker.hidePopover();
            trigger.focus({ preventScroll: true });
        }

        for (const button of [previous, next]) {
            button.addEventListener('click', () => {
                const step = Number(button.dataset.step);
                const target = monthly ? utcDate(year + step, month) : utcDate(year, month + step);
                navigate(valueOf(target, monthly));
                if (button.disabled) grid.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
            });
        }
        yearField.addEventListener('change', () => {
            const proposed = yearField.valueAsNumber;
            if (!Number.isInteger(proposed)) {
                yearField.value = String(year);
                return;
            }
            const newYear = Math.max(minimumYear, Math.min(maximumYear, proposed));
            navigate(valueOf(utcDate(newYear, month), monthly));
        });
        yearField.addEventListener('keydown', event => {
            if (event.key !== 'Enter') return;
            event.preventDefault();
            yearField.blur();
            grid.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
        });
        grid.addEventListener('click', event => {
            const button = event.target.closest('button[data-value]');
            if (button) select(button.dataset.value);
        });
        grid.addEventListener('keydown', event => {
            const delta = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: monthly ? -3 : -7, ArrowDown: monthly ? 3 : 7 }[event.key];
            if (!delta || !event.target.matches('button[data-value]')) return;
            event.preventDefault();
            const date = dateOf(event.target.dataset.value);
            if (monthly) date.setUTCMonth(date.getUTCMonth() + delta);
            else date.setUTCDate(date.getUTCDate() + delta);
            const targetYear = date.getUTCFullYear();
            navigate(targetYear < minimumYear ? min : targetYear > maximumYear ? max : valueOf(date, monthly), true);
        });
        currentButton.addEventListener('click', () => select(current));
        picker.addEventListener('beforetoggle', event => {
            if (event.newState !== 'open') return;
            const format = monthly ? /^\d{4}-\d{2}$/ : /^\d{4}-\d{2}-\d{2}$/;
            const selected = format.test(input.value) && !Number.isNaN(dateOf(input.value).getTime()) ? input.value : current;
            navigate(selected);
        });
        picker.addEventListener('toggle', event => {
            if (event.newState !== 'open') return;
            position();
            grid.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
        });
        addEventListener('resize', position);
        addEventListener('scroll', position, true);
    }
})();
