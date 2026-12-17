'use strict';

const { readBody, sendJson, sendText } = require('./http-util');

/**
 * Service directory / routing / content placeholders.
 *
 * Client contract observed in Quaxly.PartyConnector:
 *  - services.json: { cdn, api, account } base URLs (https outside loopback).
 *  - routing: POST {api}/user/v1/external/routing/route -> JSON {host, serviceGroup,
 *    apiEndpoint, socketEndpoint, region}. Client rejects pokemon.com hosts and requires
 *    apiEndpoint same-origin with the services.json api base.
 *  - GameSettings: {cdn}/rainier/GameSettings/<version>/GameSettings.json -> {"data":{...}}.
 */
function createServicesHandler(store, config, log, capture) {
  return async function handleServices(req, res, url) {
    const path = url.pathname;

    if (path === '/services.json' && req.method === 'GET') {
      sendJson(res, 200, {
        cdn: config.publicUrl + '/cdn/',
        api: config.publicUrl + '/api/',
        account: config.publicUrl + '/'
      });
      return true;
    }

    if (path === '/health' || path === '/api/health') {
      sendJson(res, 200, {
        ok: true,
        service: 'ptcgl-lan-server',
        version: config.version,
        phase: 'phase-1',
        partyId: config.partyId,
        publicUrl: config.publicUrl,
        stats: store.stats()
      });
      return true;
    }

    if (path === '/api/lan/info' && req.method === 'GET') {
      sendJson(res, 200, {
        name: config.serverName,
        partyId: config.partyId,
        servicesUrl: config.publicUrl + '/services.json',
        websocketUrl: config.wsPublicUrl + '/ws',
        httpBase: config.publicUrl
      });
      return true;
    }

    if (path.endsWith('/user/v1/external/routing/route')) {
      // The real client may send a FlatBuffers or JSON QueryRouteRequest; the body is
      // logged for protocol capture and a route pointing back at this LAN server is returned.
      const raw = await readBody(req, 256 * 1024);
      if (log && raw.length) log.debug(`routing request (${raw.length} bytes, content-type=${req.headers['content-type'] || ''})`);
      const apiBase = config.publicUrl + '/api/';
      sendJson(res, 200, {
        host: config.serverName,
        serviceGroup: config.serviceGroup,
        apiEndpoint: apiBase,
        socketEndpoint: config.wsPublicUrl + '/ws',
        region: config.region
      });
      return true;
    }

    if (path.startsWith('/cdn/rainier/GameSettings/') && path.endsWith('/GameSettings.json') && req.method === 'GET') {
      // Minimal placeholder so the client's GameSettings parser can read {"data": {...}}.
      // Phase 2 must fill in the real key set once captured from a live session.
      sendJson(res, 200, {
        data: {
          contentpath: '/cdn',
          env_redirect_enabled: 'false',
          legal_editdate: '',
          legal_path: ''
        }
      });
      return true;
    }

    if (path.startsWith('/cdn/') && req.method === 'GET') {
      sendText(res, 404, 'Not found in LAN content mirror (Phase 2: mirror/proxy official CDN assets here).');
      return true;
    }

    if (path.startsWith('/api/')) {
      const raw = await readBody(req, 512 * 1024).catch(() => Buffer.alloc(0));
      if (capture) capture.recordHttp(req.method, path + url.search, req.headers, raw);
      if (log) log.warn(`unimplemented API: ${req.method} ${path}`);
      sendJson(res, 404, { code: 'NOT_IMPLEMENTED', message: 'LAN server Phase 1 does not implement ' + req.method + ' ' + path });
      return true;
    }

    return false;
  };
}

module.exports = { createServicesHandler };
