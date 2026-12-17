import { chromium } from 'playwright-core';
const browser = await chromium.launch({channel: 'msedge'});
try {
    const pages = await Promise.all([browser.newPage(), browser.newPage()]);
    const [a,b] = pages;
    await Promise.all(pages.map(p => p.goto(new URL('/connection/index.html', process.env.TEST_ORIGIN ?? 'http://127.0.0.1:5088').href)));
    await a.locator('#offer').click();
    async function exchange(from,to) {
        await from.waitForFunction(() => document.querySelector('#local').value.length > 0);
        await to.locator('#remote').fill(await from.locator('#local').inputValue());
        await to.locator('#apply').click();
    }
    await exchange(a,b);
    await exchange(b,a);
    await a.locator('#probe').click();
    await a.getByText('Karşı cihaz deneme mesajını yanıtladı.').waitFor();
    await b.locator('#end').click();
    await a.getByText(/Bağlantı kapandı|Bağlantı koptu/).waitFor();
    await a.locator('#remote').fill('geçersiz');
    await a.locator('#apply').click();
    await a.getByText(/Bağlantı kurulamadı/).waitFor();
    console.log('Teklif, yanıt, mesaj, karşı uçtan kesme ve geçersiz kod doğrulandı.');
} finally {
    await browser.close();
}
