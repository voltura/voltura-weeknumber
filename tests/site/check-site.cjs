// See docs/validation.md for setup. Run npm test in tests/site.
// Optional PW_BROWSER=webkit or firefox.
// Set WEEKNUMBER_SITE_URL=https://weeknumber.voltura.se to check a deployment.
const { after, before, test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const playwright = require('playwright');

// Render the site's simple Liquid substitutions in memory unless a deployment
// was specified. Neither mode downloads installers or follows external links.
const root = path.resolve(__dirname, '../..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const deployment = process.env.WEEKNUMBER_SITE_URL;
const site = { url: new URL(deployment || 'https://weeknumber.test').origin,
  data: { downloads: JSON.parse(read('_data/downloads.json')) } };
const html = read('_layouts/default.html')
  .replace('{{ content }}', read('index.html').replace(/^---[\s\S]*?---\s*/, ''))
  .replace(/{{\s*site\.([\w.]+)\s*}}/g, (_, key) => key.split('.').reduce((data, prop) => data[prop], site));
let browser;
before(async () => { browser = await playwright[process.env.PW_BROWSER || 'chromium'].launch(); });
after(async () => { await browser?.close(); });

async function open(t, { width = 1366, height = 768, javaScriptEnabled = true, blockScript = false,
  init, time = '2026-12-29T11:00:00Z' } = {}) {
  const page = await browser.newPage({ viewport: { width, height }, javaScriptEnabled, timezoneId: 'Europe/Stockholm' });
  t.after(() => page.close());
  page.setDefaultTimeout(15000);
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.context().route('**/*', route => {
    const { origin, pathname } = new URL(route.request().url());
    if (origin !== site.url || (blockScript && pathname === '/assets/site.js')) return route.abort();
    if (deployment) return route.continue();
    if (pathname === '/') return route.fulfill({ contentType: 'text/html; charset=utf-8', body: html });
    if (!/^\/(assets|docs\/images)\/[\w./-]+$/.test(pathname)) return route.abort();
    return route.fulfill({ path: path.join(root, pathname) });
  });
  if (init) await page.addInitScript(init);
  if (time && javaScriptEnabled) await page.clock.setFixedTime(new Date(time));
  await page.goto(site.url);
  if (javaScriptEnabled) await page.evaluate(() => document.fonts.ready);
  assert.deepEqual(errors, []);
  return page;
}

test('download buttons and digests match all three packages in this release', async t => {
  const page = await open(t);
  const { version, full, standard, portable } = site.data.downloads;
  assert.equal(version, JSON.parse(read('version.json')).version);
  const releases = 'https://github.com/voltura/voltura-weeknumber/releases/';
  const links = page.locator('#download a[href*="/releases/download/"]');
  assert.equal(await links.count(), 3);
  assert.equal(await page.locator('#download a[href*="/releases/tag/"]').getAttribute('href'),
    releases + 'tag/v' + version);
  for (const [i, file] of [full, standard, portable].entries()) {
    assert.equal(await links.nth(i).getAttribute('href'), releases + 'download/v' + version + '/' + file.file);
    assert.ok((await links.nth(i).textContent()).includes(file.mb + ' MB'));
    assert.equal(await page.locator('#download dt').nth(i).textContent(), file.file);
    assert.match(file.sha256, /^[0-9a-f]{64}$/);
    assert.equal(await page.locator('#download dd code').nth(i).textContent(), file.sha256);
  }
});

test('every language, theme and preview combination loads a matching image', async t => {
  const page = await open(t, { width: 390, height: 844 });
  const buttons = page.locator('button[data-screen]');
  assert.equal(await buttons.count(), 4);
  for (const language of ['en', 'sv']) {
    if (language === 'sv') await page.click('#language');
    for (const theme of ['dark', 'light']) {
      if (await page.locator('html').getAttribute('data-theme') !== theme) await page.click('#theme');
      for (const button of await buttons.all()) {
        await button.click();
        const path = '/docs/images/' + language + '/' + await button.getAttribute('data-screen') + '-' + theme + '.png';
        assert.equal(await page.getAttribute('#zoom', 'href'), path);
        assert.equal(await page.getAttribute('#preview', 'src'), path);
        await page.locator('#preview').scrollIntoViewIfNeeded();
        await page.locator('#preview').evaluate(image => image.decode());
        assert.ok((await page.getAttribute('#preview', 'alt')).includes(await button.locator('strong').innerText()));
      }
    }
  }
});

test('logo returns to the start from the help section', async t => {
  const page = await open(t);
  await page.click('[href="#help"]');
  assert.ok(await page.evaluate(() => scrollY > 500));
  await page.click('header .brand');
  assert.equal(await page.evaluate(() => scrollY), 0);
});

test('disabled JavaScript leaves direct preview links and a legible header', async t => {
  const page = await open(t, { javaScriptEnabled: false, width: 390 });
  await page.click('[href="#features"]');
  assert.notEqual(await page.locator('header').evaluate(el => getComputedStyle(el).backgroundColor), 'rgba(0, 0, 0, 0)');
  assert.equal(await page.locator('.choices a[href$=".png"]').count(), 4);
  assert.equal(await page.locator('.enhanced:visible').count(), 0);
});

test('a failed script download does not expose a blank calendar with inert controls', async t => {
  const page = await open(t, { blockScript: true });
  assert.equal(await page.locator('.enhanced:visible').count(), 0);
  assert.ok(await page.locator('.demo img').isVisible());
});

test('tall tray screenshot stays inside its link and clear of mobile controls', async t => {
  const page = await open(t, { width: 390 });
  await page.click('[data-screen="tray-calendar-month"]');
  await page.locator('#preview').evaluate(img => img.decode());
  const image = await page.locator('#preview').boundingBox();
  const link = await page.locator('#zoom').boundingBox();
  const controls = await page.locator('.choices').boundingBox();
  assert.ok(image.y + image.height <= link.y + link.height + 1);
  assert.ok(image.y + image.height < controls.y);
});

test('lightbox leaves the entire screenshot visible and the underlying page still', async t => {
  const page = await open(t);
  await page.click('#zoom');
  await page.locator('#lightbox img').evaluate(img => img.decode());
  const image = await page.locator('#lightbox img').boundingBox();
  const close = await page.locator('.dismiss').boundingBox();
  assert.ok(close.y + close.height <= image.y || image.y + image.height <= close.y);
  assert.equal(await page.evaluate(() => getComputedStyle(document.documentElement).overflowY), 'hidden');
  await page.keyboard.press('Escape');
  assert.ok(await page.locator('#lightbox').isHidden());
  assert.notEqual(await page.evaluate(() => getComputedStyle(document.documentElement).overflowY), 'hidden');
});

test('a late failed copy cannot display an earlier week after the selection changes', async t => {
  const page = await open(t, { init: () => {
    Object.defineProperty(navigator, 'clipboard', { value: {
      writeText: () => new Promise((_, reject) => { window.rejectCopy = reject; })
    } });
  } });
  await page.click('#copy-week');
  await page.locator('#weeks button').first().click();
  await page.evaluate(() => window.rejectCopy());
  assert.equal(await page.textContent('#feedback'), '');
});

test('a denied second copy cancels the previous success message and shows selectable dates', async t => {
  const page = await open(t, { init: () => {
    let calls = 0;
    Object.defineProperty(navigator, 'clipboard', { value: {
      writeText: async () => { if (calls++) throw new Error('denied'); }
    } });
  } });
  await page.click('#copy-week');
  assert.equal(await page.textContent('#copy-label'), 'Copied');
  await page.click('#copy-week');
  assert.equal(await page.textContent('#copy-label'), 'Copy');
  assert.equal(await page.textContent('#feedback'), '2026-W53 · 2026-12-28/2027-01-03');
});

test('browsing January when its first row contains today survives a midnight refresh', async t => {
  const page = await open(t);
  await page.click('#next');
  assert.equal(await page.textContent('#ref'), '2026-W53');
  await page.clock.setFixedTime(new Date('2026-12-30T00:01:00Z'));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  assert.equal(await page.textContent('#month'), 'January 2027');
  assert.equal(await page.textContent('#ref'), '2026-W53');
});

test('a day change preserves keyboard focus on a week row', async t => {
  const page = await open(t);
  const row = page.locator('#weeks button').first();
  await row.focus();
  await page.clock.setFixedTime(new Date('2026-12-30T00:01:00Z'));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  assert.ok(await row.evaluate(el => document.activeElement === el));
});

test('on returning to the page, Today follows local midnight and ISO week year', async t => {
  const page = await open(t, { time: '2027-01-03T22:59:55Z' });
  assert.equal(await page.textContent('#ref'), '2026-W53');
  await page.clock.setFixedTime(new Date('2027-01-03T23:00:01Z'));
  await page.evaluate(() => document.dispatchEvent(new Event('visibilitychange')));
  assert.equal(await page.textContent('#ref'), '2027-W01');
  assert.equal(await page.textContent('.current'), '4');
});

test('the highlighted date has an accessible equivalent in both languages', async t => {
  const page = await open(t);
  const current = page.locator('#weeks .row:has(.current) button');
  assert.match(await current.getAttribute('aria-label'), /today.*29/i);
  await page.click('#language');
  assert.match(await current.getAttribute('aria-label'), /idag.*29/i);
});

test('a week button is labelled by its week number and works across the entire row', async t => {
  const page = await open(t, { width: 320 });
  const row = page.locator('#weeks .row').first();
  const button = page.locator('#weeks button').first();
  assert.ok((await button.getAttribute('aria-label')).includes(await button.innerText()));
  await row.scrollIntoViewIfNeeded();
  const bounds = await row.boundingBox();
  await page.mouse.click(bounds.x + bounds.width - 15, bounds.y + bounds.height / 2);
  assert.equal(await page.textContent('#ref'), '2026-W49');
});

test('calendar remains usable without Intl date range formatting', async t => {
  const page = await open(t, { init: () => { delete Intl.DateTimeFormat.prototype.formatRange; } });
  assert.equal(await page.textContent('#ref'), '2026-W53');
  assert.match(await page.textContent('#range'), /28 Dec 2026.*3 Jan 2027/);
  await page.click('#next');
  assert.equal(await page.textContent('#month'), 'January 2027');
});

test('large text keeps dates aligned under their weekdays and all controls reachable', async t => {
  const page = await open(t, { width: 901 });
  await page.evaluate(() => { document.documentElement.style.fontSize = '150%'; });
  for (const width of [901, 320]) {
    await page.setViewportSize({ width, height: 768 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    const offset = await page.evaluate(() => {
      const centres = row => [...row.children].slice(1).map(cell => {
        const { x, width } = cell.getBoundingClientRect();
        return x + width / 2;
      });
      const heading = centres(document.querySelector('#days'));
      return Math.max(...[...document.querySelectorAll('#weeks .row')]
        .flatMap(row => centres(row).map((x, i) => Math.abs(x - heading[i]))));
    });
    assert.ok(offset <= 1, 'column offset ' + offset);
  }
});
