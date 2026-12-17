'use strict';

const dgram = require('dgram');
const os = require('os');

const DISCOVERY_REQUEST = 'PTCGL_LAN_DISCOVER';

function listLocalIPv4() {
  const out = [];
  const ifaces = os.networkInterfaces();
  for (const name of Object.keys(ifaces)) {
    for (const info of ifaces[name] || []) {
      if (info.family === 'IPv4' && !info.internal) out.push(info.address);
    }
  }
  return out;
}

function guessedPublicUrl(port, useTls) {
  const ips = listLocalIPv4();
  const host = ips.length ? ips[0] : '127.0.0.1';
  return (useTls ? 'https' : 'http') + '://' + host + ':' + port;
}

/**
 * UDP LAN discovery: listens for PTCGL_LAN_DISCOVER and answers with the service JSON;
 * also broadcasts a periodic announcement so LAN clients can find the NAS server.
 */
function createLanDiscovery(config, log) {
  const port = config.discoveryPort;
  let socket = null;
  let timer = null;
  let bound = false;

  function payload() {
    return Buffer.from(JSON.stringify({
      service: 'ptcgl-lan',
      name: config.serverName,
      partyId: config.partyId,
      servicesUrl: config.publicUrl + '/services.json',
      websocketUrl: config.wsPublicUrl + '/ws',
      version: config.version
    }));
  }

  function start() {
    if (bound || !config.discoveryEnabled) return;
    socket = dgram.createSocket({ type: 'udp4', reuseAddr: true });
    socket.on('error', (err) => {
      if (log) log.warn(`LAN discovery disabled: ${err.message}`);
      bound = false;
      try { socket.close(); } catch { /* ignore */ }
      socket = null;
    });
    socket.on('message', (msg, rinfo) => {
      if (msg.toString('utf8').trim() === DISCOVERY_REQUEST) {
        try { socket.send(payload(), rinfo.port, rinfo.address); } catch { /* ignore */ }
      }
    });
    socket.bind(port, () => {
      bound = true;
      try { socket.setBroadcast(true); } catch { /* ignore */ }
      if (log) log.info(`LAN discovery listening on UDP ${port}`);
      const announce = () => {
        if (!bound) return;
        const data = payload();
        for (const addr of ['255.255.255.255', ...listLocalIPv4().map((ip) => ip.replace(/\.\d+$/, '.255'))]) {
          try { socket.send(data, port, addr); } catch { /* ignore */ }
        }
      };
      timer = setInterval(announce, 5000);
      if (timer.unref) timer.unref();
    });
  }

  function stop() {
    if (timer) clearInterval(timer);
    timer = null;
    bound = false;
    if (socket) {
      try { socket.close(); } catch { /* ignore */ }
      socket = null;
    }
  }

  return { start, stop, payload };
}

module.exports = { createLanDiscovery, listLocalIPv4, guessedPublicUrl, DISCOVERY_REQUEST };
