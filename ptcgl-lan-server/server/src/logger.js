'use strict';

function createLogger(prefix = '[lan]') {
  const ts = () => new Date().toISOString();
  return {
    info: (msg) => console.log(`${ts()} INFO  ${prefix} ${msg}`),
    warn: (msg) => console.warn(`${ts()} WARN  ${prefix} ${msg}`),
    error: (msg) => console.error(`${ts()} ERROR ${prefix} ${msg}`),
    debug: (msg) => { if (process.env.PTCGL_LAN_DEBUG) console.log(`${ts()} DEBUG ${prefix} ${msg}`); }
  };
}

module.exports = { createLogger };
