const el = id => document.getElementById(id);
let peer, channel, challenge, timeout;
const status = message => { el('status').textContent = message; };

function close(message) {
    const old = peer;
    peer = channel = challenge = null;
    clearTimeout(timeout);
    old?.close();
    for (const id of ['local', 'remote']) el(id).value = '';
    el('offer').disabled = el('apply').disabled = false;
    el('end').disabled = el('probe').disabled = true;
    status(message);
}

function attach(pc, data) {
    channel = data;
    data.onopen = () => {
        if (peer !== pc) return;
        el('probe').disabled = false;
        status('Veri kanalı açık.');
    };
    data.onclose = () => { if (peer === pc) close('Bağlantı kapandı.'); };
    data.onmessage = ({data: payload}) => {
        if (peer !== pc || typeof payload !== 'string') return;
        if (/^ping:[a-f0-9-]{36}$/.test(payload)) data.send('pong:' + payload.slice(5));
        else if (challenge && payload === 'pong:' + challenge) {
            clearTimeout(timeout);
            challenge = null;
            el('probe').disabled = false;
            status('Karşı cihaz deneme mesajını yanıtladı.');
        }
    };
}

function start() {
    const pc = new RTCPeerConnection();
    peer = pc;
    el('end').disabled = false;
    el('offer').disabled = true;
    pc.ondatachannel = event => {
        if (peer === pc && event.channel.label === 'connection-check') attach(pc, event.channel);
        else event.channel.close();
    };
    pc.onconnectionstatechange = () => {
        if (peer === pc && ['failed', 'disconnected'].includes(pc.connectionState))
            close('Bağlantı koptu. Yeni teklif oluşturabilirsiniz.');
    };
    return pc;
}

async function negotiate(createOffer) {
    let pc = peer;
    el('apply').disabled = true;
    try {
        const incoming = createOffer ? null : JSON.parse(el('remote').value);
        if (!createOffer && (incoming?.type !== (pc ? 'answer' : 'offer') || typeof incoming.sdp !== 'string'))
            throw new Error();
        pc ??= start();
        if (incoming) await pc.setRemoteDescription(incoming);
        if (peer !== pc) return;
        if (incoming?.type === 'answer') {
            status('Veri kanalının açılması bekleniyor…');
            return;
        }
        if (createOffer) attach(pc, pc.createDataChannel('connection-check'));
        status('Bağlantı adresleri toplanıyor…');
        await pc.setLocalDescription();
        const deadline = Date.now() + 15000;
        while (peer === pc && pc.iceGatheringState !== 'complete') {
            if (Date.now() > deadline) throw new Error();
            await new Promise(resolve => setTimeout(resolve, 100));
        }
        if (peer !== pc) return;
        el('local').value = JSON.stringify(pc.localDescription);
        el('apply').disabled = !createOffer;
        status(createOffer ? 'Teklif hazır. Diğer cihazın yanıtını girin.' : 'Yanıt hazır. Birinci cihaza gönderin.');
    } catch {
        if (pc === peer || !peer) close('Bağlantı kurulamadı. Kodu kontrol edip yeni teklif oluşturun.');
    }
}

el('offer').onclick = () => negotiate(true);
el('apply').onclick = () => negotiate(false);
el('end').onclick = () => close('Bağlantıyı kestiniz.');
el('probe').onclick = () => {
    if (channel?.readyState !== 'open') return;
    challenge = crypto.randomUUID();
    el('probe').disabled = true;
    channel.send('ping:' + challenge);
    status('Yanıt bekleniyor…');
    timeout = setTimeout(() => close('Yanıt zaman aşımına uğradı.'), 5000);
};
window.addEventListener('pagehide', () => close('Oturum kapalı.'));
