import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { chromium } from 'playwright-core';

const relay = process.argv.includes('--relay');
const servers = [];
if (relay) {
    const { TURN_URL: urls, TURN_USER: username, TURN_PASSWORD: credential } = process.env;
    if (!/^turns?:/i.test(urls ?? '') || !username || !credential)
        throw new Error('TURN_URL, TURN_USER ve TURN_PASSWORD gerekli.');
    servers.push({ urls, username, credential });
}

const browser = await chromium.launch({ channel: 'msedge', headless: true });
try {
    const pages = await Promise.all([browser.newPage(), browser.newPage()]);
    for (const page of pages) {
        await page.evaluate(config => {
            const peer = new RTCPeerConnection(config);
            window.peer = peer;
            peer.ondatachannel = ({ channel }) => {
                window.receiver = channel;
                channel.onmessage = event => channel.send(event.data);
            };
        }, { iceServers: servers, iceTransportPolicy: relay ? 'relay' : 'all' });
    }
    const [sender, receiver] = pages;
    await sender.evaluate(() => {
        window.channel = peer.createDataChannel('connection-check');
        channel.onmessage = event => { window.reply = event.data; };
    });

    async function description(page, remote) {
        await page.evaluate(async remote => {
            if (remote) await peer.setRemoteDescription(remote);
            await peer.setLocalDescription();
        }, remote);
        await page.waitForFunction(() => peer.iceGatheringState === 'complete', null, { timeout: 15000 });
        return page.evaluate(() => peer.localDescription.toJSON());
    }

    const offer = await description(sender, null);
    const answer = await description(receiver, offer);
    await sender.evaluate(answer => peer.setRemoteDescription(answer), answer);
    await sender.waitForFunction(() => channel.readyState === 'open', null, { timeout: 15000 });
    const message = randomUUID();
    await sender.evaluate(message => channel.send(message), message);
    await sender.waitForFunction(message => window.reply === message, message, { timeout: 5000 });

    for (const page of pages) {
        const types = await page.evaluate(async () => {
            const stats = await peer.getStats();
            const transport = [...stats.values()].find(row => row.selectedCandidatePairId);
            const pair = stats.get(transport.selectedCandidatePairId);
            return [pair.localCandidateId, pair.remoteCandidateId].map(id => stats.get(id).candidateType);
        });
        assert.deepEqual(types, relay ? ['relay', 'relay'] : ['host', 'host']);
    }
    console.log(relay ? 'TURN üzerinden çift yönlü veri doğrulandı.' : 'Doğrudan çift yönlü veri doğrulandı.');
} finally {
    await browser.close();
}
