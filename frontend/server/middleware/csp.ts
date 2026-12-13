// Content-Security-Policy on Nuxt's own responses (docs/PLAN.md §5.11, R-F12; moved here from the
// Caddyfile, §4.4). Production only: Vite's dev server needs eval and its websocket.
// Not on the proxied paths (server/middleware/proxy.ts): the backoffice and its App_Plugins bring
// their own scripts, media files and §5 JSON need none, and proxyRequest would carry a header set
// here onto Umbraco's answer. Each valid `scriptDomains` host from the settings node (the same
// cached read the pages use, umbraco.ts) joins script-src, connect-src, img-src and frame-src.
// ponytail: 'unsafe-inline' scripts for Nuxt's inline config script, gtag and the editor's code;
// per-request nonce if a strict CSP is asked for.
const PROXIED = /^\/(?:umbraco|App_Plugins\/|media\/|api\/)/

const policy = (hosts: string[]) => {
  const h = hosts.length ? ` ${hosts.join(' ')}` : ''
  return [
    "default-src 'self'",
    `script-src 'self' 'unsafe-inline' https://www.googletagmanager.com${h}`,
    "style-src 'self' 'unsafe-inline'",
    `img-src 'self' data: blob: https://tile.openstreetmap.org https://*.google-analytics.com https://*.googletagmanager.com${h}`,
    `connect-src 'self' https://*.google-analytics.com https://*.analytics.google.com https://*.googletagmanager.com${h}`,
    `frame-src 'self'${h}`,
    "font-src 'self'",
    "object-src 'none'",
    "base-uri 'self'",
    "form-action 'self'",
    "frame-ancestors 'none'",
  ].join('; ')
}

export default defineEventHandler(async (event) => {
  if (import.meta.dev || PROXIED.test(event.path)) return
  let hosts: string[] = []
  try {
    hosts = (await getSettings(event)).scriptDomains
  } catch {
    // Umbraco unreachable: the base policy still applies (the page shows its error state anyway).
  }
  setResponseHeader(event, 'content-security-policy', policy(hosts))
})
