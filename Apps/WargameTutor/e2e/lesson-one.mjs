// Plays lesson one in a real browser: node lesson-one.mjs <url> [screenshot folder]
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';

// require() also finds a globally installed Playwright; import does not.
const { chromium, devices } = createRequire(import.meta.url)('playwright');

const [url, shots] = process.argv.slice(2);
assert(url, 'Usage: node lesson-one.mjs <url> [screenshot folder]');

const browser = await chromium.launch();
try {
    for (const [name, options] of [
        ['desktop', { viewport: { width: 1280, height: 900 }, deviceScaleFactor: 2 }],
        ['phone', { ...devices['Pixel 7'] }],
    ]) {
        const page = await browser.newPage(options);
        const problems = [];
        page.on('console', (m) => m.type() === 'error' && problems.push(m.text()));
        page.on('pageerror', (e) => problems.push(String(e)));
        await play(page, name, options.hasTouch);
        assert.deepEqual(problems, []);
        await page.close();
        console.log(`${name}: passed`);
    }
    await refusesBrokenPack();
    await worksWithoutWebGl();
} finally {
    await browser.close();
}

async function refusesBrokenPack() {
    const page = await browser.newPage();
    await page.route('**/units/raiders.json', (route) => route.fulfill({ body: '{ "id": 5 }' }));
    await page.goto(url);
    await page.getByRole('heading', { name: 'The lesson could not be loaded' }).waitFor();
    await page.getByRole('listitem').filter({ hasText: 'units/raiders.json' }).first().waitFor();
    await page.close();
    console.log('broken pack: passed');
}

async function worksWithoutWebGl() {
    const page = await browser.newPage();
    await page.addInitScript(() => {
        HTMLCanvasElement.prototype.getContext = () => null;
    });
    await page.goto(url);
    await page.getByText('The battlefield cannot be drawn').waitFor();
    await page.getByRole('button', { name: 'Continue', exact: true }).click();
    await page.getByRole('button', { name: 'Shoot the Dust Raiders' }).click();
    await page.getByText('Yes, the Dust Raiders are in range').waitFor();
    await page.close();
    console.log('no WebGL: passed');
}

async function play(page, name, hasTouch) {
    const shot = async (label) =>
        shots && (await page.screenshot({ path: `${shots}/${name}-${label}.png`, fullPage: true }));
    const button = (label) => page.getByRole('button', { name: label, exact: true });
    const feedback = page.locator('.feedback');
    const canvas = page.locator('canvas');
    // The lesson's battlefield is 44 by 30 inches, with its origin at the bottom left.
    const clickBoard = async (x, y) => {
        const box = await canvas.boundingBox();
        const position = { x: (x / 44) * box.width, y: (1 - y / 30) * box.height };
        await (hasTouch ? canvas.tap({ position }) : canvas.click({ position }));
    };

    await page.goto(url);
    await page.getByRole('heading', { name: 'Guided attack' }).waitFor();
    await button('Continue').click();
    await page.getByText('Select a unit').waitFor();
    // The board is drawn once its texture has loaded, so wait for the hover cursor to react.
    const box = await canvas.boundingBox();
    await page.waitForFunction(
        ([x, y]) => {
            const c = document.querySelector('canvas');
            c.dispatchEvent(new PointerEvent('pointermove', { pointerType: 'mouse', clientX: x, clientY: y }));
            return c.classList.contains('selectable');
        },
        [box.x + (40 / 44) * box.width, box.y + box.height / 2],
    );
    await canvas.dispatchEvent('pointerleave', { pointerType: 'mouse' });
    await shot('choose');

    await clickBoard(40, 15);
    await feedback.getByText('Too far').waitFor();
    await clickBoard(4, 15);
    await feedback.getByText('your own troops').waitFor();
    await clickBoard(20, 15);
    await feedback.getByText('Yes, the Dust Raiders are in range').waitFor();
    await button('Continue').click();

    await button('6+').click();
    await feedback.getByText('A plus sign means').waitFor();
    await button('4+').click();
    await button('Roll the dice').click();
    assert.equal(await page.locator('.die').count(), 10);
    assert.equal(await page.locator('.die.out').count(), 5);
    await shot('hit');
    await button('Continue').click();

    await button('3+').click();
    await button('Roll the dice').click();
    await button('Continue').click();
    await button('6+').click();
    await button('Roll the dice').click();
    await page.getByText('Armour stopped 1 shot.').waitFor();
    await button('Continue').click();
    await page.getByText('You destroyed 2 models, leaving 3.').waitFor();
    await page.getByText('3 of 5 models left').waitFor();
    await shot('damage');
    await button('Continue').click();
    await button('Continue').click();

    await page.getByRole('heading', { name: 'On your own' }).waitFor();
    await button('Continue').click();
    await shot('unaided');
    // The second time, use the keyboard and the list instead of the board.
    await button('Shoot the Shellback Guard').focus();
    await page.keyboard.press('Enter');
    await feedback.getByText('Yes, the Shellback Guard are in range').waitFor();

    // The dice are random, so the attack may end early. Answer whatever is asked.
    const answers = { Hit: '4+', Wound: '5+', Save: '4+' };
    for (let i = 0; i < 20; i++) {
        if (await page.getByRole('heading', { name: 'Lesson complete' }).isVisible()) break;
        const asksForPrediction = await button('2+').isVisible();
        const stage = await page.locator('.stages [aria-current]').allInnerTexts();
        const before = await page.locator('.panel').innerText();
        if (asksForPrediction) await button(answers[stage[0]]).click();
        else await page.locator('.controls .primary').click();
        await page.waitForFunction((t) => document.querySelector('.panel').innerText !== t, before);
    }
    await page.getByText('Guided attack: 3 mistakes').waitFor();
    await page.getByText('On your own: no mistakes').waitFor();
    await shot('finished');

    await button('Play again').click();
    await page.getByRole('heading', { name: 'Guided attack' }).waitFor();
}
