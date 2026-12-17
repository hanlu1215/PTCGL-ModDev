// Development diagnostic: tiny logging HTTP proxy on 127.0.0.1:7899 that logs request
// targets and forwards everything to the local Clash/mihomo mixed port 127.0.0.1:7890.
import net from 'node:net';
import fs from 'node:fs';

const LISTEN = 7899;
const UPSTREAM = { host: '127.0.0.1', port: 7890 };
const LOG = 'D:/PTCGL-ModDev/reports/screenshots/proxy_targets.log';
fs.writeFileSync(LOG, '');

function log(line) {
  fs.appendFileSync(LOG, new Date().toISOString() + ' ' + line + '\n');
}

net.createServer(client => {
  let header = Buffer.alloc(0);
  let upstream = null;
  let connected = false;

  const onClientData = chunk => {
    if (connected) { upstream.write(chunk); return; }
    header = Buffer.concat([header, chunk]);
    const idx = header.indexOf('\r\n\r\n');
    if (idx === -1) return;
    const head = header.subarray(0, idx + 4);
    const rest = header.subarray(idx + 4);
    const firstLine = head.toString('latin1').split('\r\n')[0];
    const m = /^CONNECT\s+([^\s]+)/i.exec(firstLine);
    log('REQ ' + firstLine);
    upstream = net.connect(UPSTREAM.port, UPSTREAM.host, () => {
      upstream.write(head);
      if (rest.length) upstream.write(rest);
    });
    connected = true;
    client.removeListener('data', onClientData);
    upstream.on('data', d => client.write(d));
    upstream.on('error', e => { log('UPSTREAM_ERR ' + e.message + ' for ' + (m ? m[1] : firstLine)); client.destroy(); });
    upstream.on('close', () => { log('UPSTREAM_CLOSE ' + (m ? m[1] : firstLine)); client.end(); });
    client.on('data', d => upstream && upstream.write(d));
  };
  client.on('data', onClientData);
  client.on('error', e => { log('CLIENT_ERR ' + e.message); if (upstream) upstream.destroy(); });
}).listen(LISTEN, '127.0.0.1', () => log('listening ' + LISTEN + ' -> ' + UPSTREAM.port));
