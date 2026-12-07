const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { chromium } = require('playwright');

async function main() {
  const css = await fs.readFile(path.join(__dirname, '../../frontend/src/app/globals.css'), 'utf8');
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 400, height: 300 }, deviceScaleFactor: 1 });
    await page.setContent(`<ul class="wish-pool-items is-list">
      ${[0, 25, 50, 100].map((progress) => `<li style="--wish-pull-progress:${progress}%"></li>`).join('')}
    </ul>`);
    await page.addStyleTag({ content: css });
    await page.addStyleTag({ content: `
      body { background: var(--card); }
      .wish-pool-items.is-list { width: 200px; padding: 0; }
      .wish-pool-items.is-list > li { height: 40px; min-height: 40px; padding: 0; border: 0; }
    ` });

    async function pixels() {
      const positions = await page.locator('.wish-pool-items > li').evaluateAll((items) => items.map((item) => {
        const rect = item.getBoundingClientRect();
        return [0.2, 0.4, 0.6, 0.9].map((x) => [Math.floor(rect.left + rect.width * x), Math.floor(rect.top + rect.height / 2)]);
      }));
      const screenshot = await page.screenshot();
      return page.evaluate(async ({ image, positions }) => {
        const img = new Image();
        img.src = `data:image/png;base64,${image}`;
        await img.decode();
        const canvas = document.createElement('canvas');
        canvas.width = img.width;
        canvas.height = img.height;
        const context = canvas.getContext('2d');
        context.drawImage(img, 0, 0);
        return positions.map((row) => row.map(([x, y]) => Array.from(context.getImageData(x, y, 1, 1).data)));
      }, { image: screenshot.toString('base64'), positions });
    }

    function assertSameColor(actual, expected) {
      assert.ok(actual.every((channel, index) => Math.abs(channel - expected[index]) <= 2),
        `Expected ${actual} to match ${expected}`);
    }

    for (const dark of [false, true]) {
      await page.evaluate((enabled) => document.documentElement.classList.toggle('dark', enabled), dark);
      const [empty, quarter, half, full] = await pixels();
      for (const pixel of empty) assert.deepEqual(pixel, empty[0]);
      assertSameColor(quarter[0], full[0]);
      assert.deepEqual(quarter[1], empty[1]);
      assertSameColor(half[1], full[1]);
      assert.deepEqual(half[2], empty[2]);
      assert.notDeepEqual(full[3], empty[3]);
      assert.ok(full[0][1] > full[0][0], 'gradient starts green');
      assert.ok(full[3][0] > full[3][1], 'gradient ends red');
      if (!dark) assert.deepEqual(empty[0], [255, 255, 255, 255]);
    }
    console.log('Wish list progress gradient passed in light and dark modes.');
  } finally {
    await browser.close();
  }
}

main().catch((error) => { console.error(error); process.exitCode = 1; });
