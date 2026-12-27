(() => {
  'use strict';
  if (!document.getElementById('weeks')) return;
  const root = document.documentElement;
  const $ = selector => document.querySelector(selector);
  const all = selector => Array.from(document.querySelectorAll(selector));
  const setText = (selector, text) => { $(selector).textContent = text; };
  function preference(key, value) {
    try {
      if (value) localStorage.setItem('weeknumber-' + key, value);
      return localStorage.getItem('weeknumber-' + key);
    } catch { return null; }
  }

  let swedish = preference('language') === 'sv';
  const tr = (en, sv) => swedish ? sv : en;
  const labels = all('[data-sv]').map(node => [node, node.textContent]);
  const names = all('[data-label-sv]').map(node => [node, node.getAttribute('aria-label')]);

  // Use local calendar fields, then UTC arithmetic to avoid daylight-saving shifts.
  const day = 86400000;
  function localDay() {
    const now = new Date();
    return Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
  }
  function monday(time) {
    return time - ((new Date(time).getUTCDay() + 6) % 7) * day;
  }
  function isoWeek(time) {
    const start = monday(time);
    const year = new Date(start + 3 * day).getUTCFullYear();
    const week = 1 + (start - monday(Date.UTC(year, 0, 4))) / (7 * day);
    return { week, code: year + '-W' + String(week).padStart(2, '0') };
  }
  const shortDate = time => new Date(time).toISOString().slice(0, 10);
  function dateFormat(options) {
    return new Intl.DateTimeFormat(tr('en-GB', 'sv-SE'), { ...options, timeZone: 'UTC' });
  }
  function weekRange(format, start) {
    const end = start + 6 * day;
    return format.formatRange ? format.formatRange(start, end) : format.format(start) + ' – ' + format.format(end);
  }
  let today = localDay();
  let view = new Date(today);
  let selected = monday(today);
  let followingToday = true;
  let copyTimer;
  let copyAttempt = 0;

  function resetCopy() {
    copyAttempt++;
    clearTimeout(copyTimer);
    setText('#copy-label', tr('Copy', 'Kopiera'));
    setText('#feedback', '');
  }

  function setWeek(start) {
    selected = start;
    const { week, code } = isoWeek(start);
    for (const row of all('#weeks button')) {
      row.setAttribute('aria-pressed', String(Number(row.dataset.start) === start));
    }
    const format = dateFormat({ day: 'numeric', month: 'short', year: 'numeric' });
    setText('.tray-number', week);
    setText('#ref', code);
    setText('#range', weekRange(format, start));
    resetCopy();
  }

  function showMonth() {
    const year = view.getUTCFullYear();
    const month = view.getUTCMonth();
    const first = monday(Date.UTC(year, month, 1));
    const last = Date.UTC(year, month + 1, 0);
    const heading = dateFormat({ month: 'long', year: 'numeric' }).format(view);
    setText('#month', heading);
    $('#prev').disabled = year === 1000 && month === 0;
    $('#next').disabled = year === 9998 && month === 11;
    const days = $('#days');
    const weeks = $('#weeks');
    const focused = weeks.contains(document.activeElement) ? document.activeElement.dataset.start : null;
    days.replaceChildren();
    weeks.replaceChildren();
    const weekday = dateFormat({ weekday: 'short' });
    const dates = dateFormat({ day: 'numeric', month: 'long', year: 'numeric' });
    for (let d = -1; d < 7; d++) {
      const label = document.createElement('span');
      label.textContent = d < 0 ? tr('Wk', 'V.') : weekday.format(first + d * day);
      days.append(label);
    }
    for (let start = first; start <= last; start += 7 * day) {
      const row = document.createElement('div');
      row.className = 'row';
      const button = document.createElement('button');
      button.type = 'button';
      button.dataset.start = start;
      const { week } = isoWeek(start);
      button.textContent = week;
      let label = tr('Week ', 'Vecka ') + week + ', ' + weekRange(dates, start);
      if (start === monday(today)) {
        label += tr('. Today is ', '. Idag är det ') + dates.format(today);
      }
      button.setAttribute('aria-label', label);
      row.append(button);
      // Only the week number labels the full-width button. The seven visual
      // dates are already represented in its localized date range.
      for (let d = 0; d < 7; d++) {
        const cell = document.createElement('span');
        const date = new Date(start + d * day);
        cell.setAttribute('aria-hidden', 'true');
        cell.textContent = date.getUTCDate();
        if (date.getUTCMonth() !== month) cell.className = 'outside';
        if (date.getTime() === today) cell.className = 'current';
        row.append(cell);
      }
      button.addEventListener('click', () => {
        followingToday = false;
        setWeek(start);
      });
      weeks.append(row);
    }
    setWeek(selected);
    if (focused) {
      const row = weeks.querySelector('[data-start="' + focused + '"]') || weeks.querySelector('[aria-pressed=true]');
      row.focus({ preventScroll: true });
    }
  }

  function move(delta) {
    view = new Date(Date.UTC(view.getUTCFullYear(), view.getUTCMonth() + delta, 1));
    followingToday = new Date(today).toISOString().slice(0, 7) === view.toISOString().slice(0, 7);
    selected = monday(followingToday ? today : view.getTime());
    showMonth();
  }
  $('#prev').onclick = () => move(-1);
  $('#next').onclick = () => move(1);
  $('#today').onclick = () => {
    followingToday = true;
    today = localDay();
    view = new Date(today);
    selected = monday(today);
    showMonth();
  };
  function refreshDay() {
    const now = localDay();
    if (now === today) return;
    if (followingToday) {
      selected = monday(now);
      view = new Date(now);
    }
    today = now;
    showMonth();
  }
  window.addEventListener('focus', refreshDay);
  window.addEventListener('pageshow', refreshDay);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) refreshDay(); });
  // Align checks with minute boundaries so a foreground tab rolls over at midnight.
  function scheduleRefresh() {
    setTimeout(() => {
      refreshDay();
      scheduleRefresh();
    }, 60000 - Date.now() % 60000);
  }
  scheduleRefresh();
  $('#copy-week').onclick = async () => {
    resetCopy();
    const attempt = copyAttempt;
    const start = selected;
    const text = isoWeek(start).code + ' · ' + shortDate(start) + '/' + shortDate(start + 6 * day);
    try {
      await navigator.clipboard.writeText(text);
      if (attempt !== copyAttempt) return;
      setText('#copy-label', tr('Copied', 'Kopierad'));
      copyTimer = setTimeout(() => setText('#copy-label', tr('Copy', 'Kopiera')), 2200);
    } catch {
      if (attempt === copyAttempt) setText('#feedback', text);
    }
  };

  // Keep the original screenshot links useful if the script cannot load.
  const choices = all('a[data-screen]').map((link, index) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.dataset.screen = link.dataset.screen;
    button.setAttribute('aria-pressed', String(index === 0));
    button.append(...link.childNodes);
    link.replaceWith(button);
    return button;
  });
  const dialog = $('#lightbox');
  function showPreview(button) {
    for (const other of choices) other.setAttribute('aria-pressed', String(other === button));
    const path = '/docs/images/' + root.lang + '/' + button.dataset.screen + '-' + root.dataset.theme + '.png';
    $('#zoom').href = path;
    $('#preview').alt = button.querySelector('strong').textContent + ' — ' + button.querySelector('span').textContent;
    $('#preview').src = path;
  }
  for (const button of choices) button.onclick = () => showPreview(button);
  $('#zoom').onclick = event => {
    if (!dialog.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    $('#lightbox img').alt = $('#preview').alt;
    $('#lightbox img').src = $('#preview').src;
    dialog.showModal();
  };
  dialog.addEventListener('click', event => {
    if (event.target === dialog) dialog.close();
  });

  function applyTheme() {
    const light = root.dataset.theme === 'light';
    $('#theme use').setAttribute('href', light ? '#night' : '#day');
    const label = light ? tr('Use dark theme', 'Välj mörkt tema') : tr('Use light theme', 'Välj ljust tema');
    $('#theme').setAttribute('aria-label', label);
    $('#theme').title = label;
    $('meta[name=theme-color]').content = light ? '#f7fbfd' : '#050e15';
    showPreview($('[data-screen][aria-pressed=true]'));
  }
  function applyLanguage() {
    document.title = tr('Voltura WeekNumber · Week numbers beside the Windows clock', 'Voltura WeekNumber · Veckonummer vid klockan i Windows');
    root.lang = tr('en', 'sv');
    for (const [node, original] of labels) node.textContent = tr(original, node.dataset.sv);
    for (const [node, original] of names) node.setAttribute('aria-label', tr(original, node.dataset.labelSv));
    setText('#language span', tr('Svenska', 'English'));
    $('#language').lang = tr('sv', 'en');
    applyTheme();
    showMonth();
  }
  $('#language').onclick = () => {
    swedish = !swedish;
    preference('language', tr('en', 'sv'));
    applyLanguage();
  };
  $('#theme').onclick = () => {
    root.dataset.theme = root.dataset.theme === 'light' ? 'dark' : 'light';
    preference('theme', root.dataset.theme);
    applyTheme();
  };
  function revealDetail() {
    const target = document.getElementById(location.hash.slice(1));
    if (target instanceof HTMLDetailsElement) target.open = true;
  }
  function header() {
    $('header').classList.toggle('scrolled', window.scrollY > 8);
  }
  for (const link of all('a[href^="#calendar-"]')) {
    link.addEventListener('click', () => { $(link.getAttribute('href')).open = true; });
  }
  window.addEventListener('hashchange', revealDetail);
  window.addEventListener('scroll', header, { passive: true });
  const scene = $('.atmosphere');
  $('.hero').addEventListener('pointermove', event => {
    if (event.pointerType !== 'mouse') return;
    scene.style.setProperty('--x', event.pageX + 'px');
    scene.style.setProperty('--y', event.pageY + 'px');
  });
  applyLanguage();
  root.classList.add('js');
  revealDetail();
  header();
})();
