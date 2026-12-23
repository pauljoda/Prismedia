import {expect, test} from '@playwright/test';

test('the page opens without errors and links between its sections', async ({page}) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto('./?section=experiences');
  await expect(page).toHaveURL(/#experiences$/);
  await expect(page.locator('#experiences')).toBeInViewport();
  expect(errors).toEqual([]);
});

test('reduced motion leaves every sheet at rest', async ({page}) => {
  await page.emulateMedia({reducedMotion: 'reduce'});
  await page.goto('./');
  await page.locator('#experiences').scrollIntoViewIfNeeded();
  expect(await page.evaluate(() => document.getAnimations().length)).toBe(0);
});

test('phone layout keeps the media labels, setup links, and folder tables within the screen', async ({page}) => {
  await page.setViewportSize({width: 390, height: 844});
  await page.goto('./');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  const download = page.locator('#platforms').getByRole('link', {name: /Download on the App Store/});
  await expect(download).toHaveAttribute('href', 'https://apps.apple.com/us/app/prismedia/id6792944211');
  await page.getByRole('contentinfo').getByRole('link', {name: 'Organize your folders'}).click();
  await expect(page.getByRole('heading', {level: 1})).toHaveText('Organize Your Media Folders');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
});

test('the page remains useful without JavaScript', async ({browser}) => {
  const context = await browser.newContext({javaScriptEnabled: false});
  const page = await context.newPage();
  await page.goto('http://127.0.0.1:3001/Prismedia/');
  await expect(page.getByRole('heading', {level: 1})).toHaveText('A clear home for all your media.');
  await expect(page.getByRole('link', {name: 'Read the setup guide'})).toBeVisible();
  await expect(page.getByRole('link', {name: 'Movies: A place for every film'})).toBeVisible();
  await expect(page.getByRole('img', {name: 'Browse a movie collection in the native Apple TV app'})).toBeVisible();
  await context.close();
});

test('media kinds can be explored with the keyboard', async ({page}) => {
  await page.goto('./');
  const movie = page.getByRole('link', {name: 'Movies: A place for every film'});
  await movie.focus();
  await expect(movie).toBeFocused();
  await movie.press('Enter');
  await expect(page).toHaveURL(/\/docs\/library\/videos$/);
});

test('hero actions lead to setup, source, and native downloads beside the app on two screens', async ({page}) => {
  await page.goto('./');
  const hero = page.locator('header').filter({has: page.getByRole('heading', {level: 1})});
  await expect(hero.getByRole('link', {name: 'Read the setup guide'})).toHaveAttribute('href', /\/docs\/getting-started\/install$/);
  await expect(hero.getByRole('link', {name: 'View on GitHub'})).toHaveAttribute('href', 'https://github.com/pauljoda/Prismedia');
  await expect(hero.getByRole('link', {name: 'App Store'})).toHaveAttribute('href', 'https://apps.apple.com/us/app/prismedia/id6792944211');
  await expect(page.locator('a[href*="testflight.apple.com"]')).toHaveCount(0);
  const web = page.getByRole('img', {name: 'Browse a movie collection in the Prismedia web app'});
  await expect.poll(() => web.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0);
  await expect(web.locator('..')).toHaveAttribute('href', /\/web-movies-live\.webp$/);
  await expect(page.getByRole('img', {name: 'Open a film in Prismedia on a phone'})).toBeVisible();
});

test('narrow phones can open the menu without overlapping service links', async ({page}) => {
  await page.setViewportSize({width: 320, height: 720});
  await page.goto('./');
  const toggle = page.getByRole('button', {name: 'Toggle navigation bar'});
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('.navbar-sidebar').getByRole('link', {name: /GitHub/})).toBeVisible();
  await expect(page.locator('.navbar-sidebar').getByRole('link', {name: /App Store/})).toBeVisible();
  await page.locator('.navbar-sidebar').getByRole('link', {name: 'How it works', exact: true}).click();
  await expect(page).toHaveURL(/#workflow$/);
  await expect.poll(() => page.locator('#workflow h2').evaluate((heading) => {
    const bar = document.querySelector('.navbar')!.getBoundingClientRect().bottom;
    const top = heading.getBoundingClientRect().top;
    return top >= bar && top < innerHeight / 2;
  })).toBe(true);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
});

test('device frames stay inside the showcase across screen sizes without captions', async ({page}) => {
  await page.goto('./');
  const showcase = page.locator('[aria-label="Prismedia on a desktop and a phone"]');
  await expect(showcase.locator('figcaption')).toHaveCount(0);
  for (const width of [320, 390, 768, 1045, 1440, 1920]) {
    await page.setViewportSize({width, height: 1000});
    const contained = await showcase.evaluate((element) => {
      const container = element.getBoundingClientRect();
      return Array.from(element.querySelectorAll('figure')).every((figure) => {
        const frame = figure.getBoundingClientRect();
        return frame.left >= container.left && frame.right <= container.right;
      });
    });
    expect(contained, `Device frame outside the showcase at ${width}px`).toBe(true);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  }
});
