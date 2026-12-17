import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { createHash, createPublicKey, generateKeyPairSync, randomBytes, sign, verify } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

const [agentPath, service = 'http://127.0.0.1:5097'] = process.argv.slice(2).filter(a => !a.startsWith('--'));
assert.ok(agentPath, 'Ajan exe yolu gerekli.');
const helper = fileURLToPath(new URL('../session/Helper.csproj', import.meta.url));
const env = { ...process.env, AISEC_PROFILE: 'e2e' + randomBytes(8).toString('hex'), AISEC_SERVICE: service };
const hex = bytes => Buffer.from(bytes).toString('hex').toUpperCase();
const sha = text => createHash('sha256').update(text).digest();
const step = text => console.log('✓ ' + text);

const phone = generateKeyPairSync('ec', { namedCurve: 'P-256' });
const phoneSpki = phone.publicKey.export({ type: 'spki', format: 'der' });
const phoneFp = hex(sha(phoneSpki));
const computerB64 = execFileSync('dotnet', ['run', '--project', helper, '--', 'setup', 'E2E telefonu', phoneSpki.toString('base64')],
    { env, encoding: 'utf8' }).trim().split(/\r?\n/).pop();
const computerKey = createPublicKey({ key: Buffer.from(computerB64, 'base64'), format: 'der', type: 'spki' });
const computerFp = hex(sha(Buffer.from(computerB64, 'base64')));
step('Test profili hazırlandı');

const oldPhone = generateKeyPairSync('ec', { namedCurve: 'P-256' });
const oldSpki = oldPhone.publicKey.export({ type: 'spki', format: 'der' });
execFileSync('dotnet', ['run', '--project', helper, '--', 'setup', 'Eski eşleşme', oldSpki.toString('base64')], { env });
const agent = spawn(agentPath, ['--tray'], { env, stdio: 'ignore' });
const browser = await chromium.launch({ channel: 'msedge', headless: true });
try {
    const page = await browser.newPage();
    const visible = await chromium.launch({ channel: 'msedge', headless: false, args: ['--window-position=0,0', '--window-size=900,700'] });
    const anim = await visible.newPage();
    await anim.setContent(`<body style="margin:0;background:#123"><canvas id=c width=900 height=700></canvas><script>
        const g = c.getContext('2d'); let t = 0;
        (function f() { t++; for (let i = 0; i < 60; i++) { g.fillStyle = 'hsl(' + ((t * 7 + i * 13) % 360) + ',80%,50%)';
          g.fillRect((i * 97 + t * 5) % 900, (i * 53 + t * 3) % 700, 80, 80); } requestAnimationFrame(f); })();</script></body>`);
    const offer = await page.evaluate(async () => {
        const peer = new RTCPeerConnection({ iceServers: [{ urls: 'stun:stun.l.google.com:19302' }] });
        window.peer = peer;
        window.log = { hello: null, pong: null, states: [] };
        peer.addTransceiver('video', { direction: 'recvonly' });
        const channel = peer.createDataChannel('control');
        window.channel = channel;
        channel.onmessage = event => {
            const m = JSON.parse(event.data);
            if (m.t === 'hello') window.log.hello = m;
            if (m.t === 'pong') window.log.pong = performance.now() - window.pingAt;
            if (m.t === 'state') window.log.states.push(m);
        };
        window.video = async () => {
            const stats = await peer.getStats();
            for (const r of stats.values())
                if (r.type === 'inbound-rtp' && r.kind === 'video')
                    return { decoded: r.framesDecoded ?? 0, width: r.frameWidth, height: r.frameHeight, fps: r.framesPerSecond ?? 0, bytes: r.bytesReceived,
                        packets: r.packetsReceived, lost: r.packetsLost, dropped: r.framesDropped, received: r.framesReceived,
                        keys: r.keyFramesDecoded, nacks: r.nackCount, plis: r.pliCount, firs: r.firCount, jitter: r.jitterBufferDelay };
            return { decoded: 0 };
        };
        window.opened = new Promise(resolve => channel.onopen = resolve);
        await peer.setLocalDescription(await peer.createOffer());
        await new Promise(resolve => {
            if (peer.iceGatheringState === 'complete') resolve();
            peer.onicegatheringstatechange = () => peer.iceGatheringState === 'complete' && resolve();
            setTimeout(resolve, 6000);
        });
        return peer.localDescription.sdp;
    });
    step('Telefon tarafı teklifi hazırladı');

    const session = hex(randomBytes(16));
    const seal = (context, payload, signingKey = phone.privateKey) => {
        const body = Buffer.from(JSON.stringify(payload)).toString('base64');
        return body + '.' + sign('sha256', Buffer.from(`${context}.${body}`, 'ascii'), signingKey).toString('base64');
    };
    const request = seal('AISEC-SESSION-1', {
        type: 'connect', phone: phoneFp, computer: computerFp, session, time: Math.floor(Date.now() / 1000), offer,
    });
    const bell = hex(sha('AISEC-BELL-1.' + computerFp)).slice(0, 32);
    const rang = await fetch(`${service}/v1/bell/${bell}`, { method: 'PUT', body: request });
    assert.equal(rang.status, 204, 'Zil isteği');
    step(`İmzalı bağlantı isteği gönderildi (${request.length} bayt)`);

    const staleRevoke = seal('AISEC-SESSION-1', {
        type: 'revoke', phone: hex(sha(oldSpki)), computer: computerFp, session: hex(randomBytes(16)),
        time: Math.floor(Date.now() / 1000),
    }, oldPhone.privateKey);
    const revoked = await fetch(`${service}/v1/bell/${bell}`, { method: 'PUT', body: staleRevoke });
    assert.equal(revoked.status, 204, 'Eski eşleşmenin iptali kabul edilmedi');
    const room = hex(sha('AISEC-RID-1.' + session)).slice(0, 32);
    let reply;
    for (let i = 0; i < 40 && !reply; i++) {
        await new Promise(r => setTimeout(r, 1000));
        const res = await fetch(`${service}/v1/pair/${room}/accept`);
        if (res.status === 200) reply = await res.text();
    }
    assert.ok(reply, 'Bilgisayar yanıt vermedi');
    const [body, signature] = reply.split('.');
    assert.ok(verify('sha256', Buffer.from(`AISEC-ANSWER-1.${body}`, 'ascii'), computerKey, Buffer.from(signature, 'base64')),
        'Yanıt imzası geçersiz');
    const answer = JSON.parse(Buffer.from(body, 'base64').toString());
    assert.equal(answer.type, 'answer');
    assert.equal(answer.session, session);
    assert.equal(answer.phone, phoneFp);
    step(`Bilgisayarın yanıtı alındı ve imzası doğrulandı (${answer.answer.match(/a=candidate/g)?.length ?? 0} aday)`);

    await page.evaluate(sdp => window.peer.setRemoteDescription({ type: 'answer', sdp }), answer.answer);
    await page.evaluate(() => Promise.race([window.opened, new Promise((_, no) => setTimeout(() => no(new Error('Kanal açılmadı')), 30000))]));
    step('Doğrudan şifreli veri kanalı açıldı');

    await page.waitForFunction(() => window.log.hello !== null, null, { timeout: 30000 });
    const hello = await page.evaluate(() => window.log.hello);
    step(`Karşılama alındı: ${hello.name}, ${hello.displays.length} ekran (${hello.displays.map(d => d.w + 'x' + d.h).join(', ')})`);
    let first = { decoded: 0 };
    for (let i = 0; i < 60 && first.decoded < 10; i++) {
        await new Promise(r => setTimeout(r, 500));
        first = await page.evaluate(() => window.video());
    }
    assert.ok(first.decoded >= 10, 'Video kareleri çözülmedi: ' + JSON.stringify(first));
    step(`Video akışı çözülüyor: ${first.width}x${first.height}, ${first.decoded} kare`);

    await page.evaluate(() => { window.pingAt = performance.now(); window.channel.send(JSON.stringify({ t: 'ping', id: 1 })); });
    await page.waitForFunction(() => window.log.pong !== null, null, { timeout: 10000 });
    step(`Gecikme ölçüldü: ${Math.round(await page.evaluate(() => window.log.pong))} ms`);

    await page.evaluate(() => window.channel.send(JSON.stringify({ t: 'quality', w: 1920, q: 70 })));
    await new Promise(r => setTimeout(r, 1500));
    const pings = await page.evaluate(async () => {
        const results = [];
        for (let i = 0; i < 15; i++) {
            window.log.pong = null;
            window.pingAt = performance.now();
            (window.control ?? window.channel).send(JSON.stringify({ t: 'ping', id: i }));
            const t0 = performance.now();
            while (window.log.pong === null && performance.now() - t0 < 5000) await new Promise(r => setTimeout(r, 2));
            results.push(window.log.pong ?? 5000);
            await new Promise(r => setTimeout(r, 150));
        }
        return results;
    });
    const sorted = [...pings].sort((a, b) => a - b);
    const rate = await page.evaluate(async () => {
        const a = await window.video(); await new Promise(r => setTimeout(r, 3000)); const b = await window.video();
        return { fps: (b.decoded - a.decoded) / 3, kbps: (b.bytes - a.bytes) * 8 / 3000, width: b.width, height: b.height };
    });
    step(`Ekran akarken ping: ortanca ${Math.round(sorted[7])} ms, en kötü ${Math.round(sorted[14])} ms`);
    step(`Video: ${rate.width}x${rate.height}, ${rate.fps.toFixed(1)} kare/sn, ${Math.round(rate.kbps)} kbit/sn`);
    if (process.env.VIDEO_STATS) console.log(JSON.stringify(await page.evaluate(() => window.video())));

    await visible.close();
    if (!process.argv.includes('--silent-phone'))
        await page.evaluate(() => window.channel.send(JSON.stringify({ t: 'bye' })));
    await new Promise(r => setTimeout(r, 1500));
    await page.waitForFunction(() => window.channel.readyState === 'closed', null, { timeout: 21000 });
    await new Promise(resolve => setTimeout(resolve, 1000));
    const stopped = await page.evaluate(() => window.video());
    await new Promise(resolve => setTimeout(resolve, 6500));
    const after = await page.evaluate(() => window.video());
    assert.equal(after.bytes, stopped.bytes, "Kesmeden sonra video verisi geldi.");
    assert.equal(after.decoded, stopped.decoded, "Kesmeden sonra video sürdü.");
    const presence = await fetch(`${service}/v1/bell/${bell}/seen`);
    assert.ok(presence.ok && Number(await presence.text()) >= 5, 'Kesmeden sonra ajan sorgulamaya devam etti.');
    step("Telefon bağlantıyı kesti; kanal, video ve ajan sorgulaması durdu.");
} finally {
    await browser.close();
    agent.kill();
    execFileSync('dotnet', ['run', '--project', helper, '--', 'cleanup'], { env });
}
