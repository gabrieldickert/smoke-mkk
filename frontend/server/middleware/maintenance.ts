// §5.17 maintenance mode (R-F19): the gate, server-side, so no page HTML leaks while it is on.
// - Not gated (R-F22: one explicit list, not "any path with a dot"): Nuxt's build assets (/_nuxt/),
//   /favicon*, the files in public/ (brand/, fonts/, logo.png, logo.webp, robots.txt — keep this
//   list in step with the directory), /api/** and everything proxy.ts forwards (/umbraco,
//   /App_Plugins, /media). The backoffice included, or editors could not switch the mode off again
//   through `web` (§4.4). Everything else is gated, Nuxt's error render (/__nuxt_error) included,
//   so a 404 or error page shows the maintenance page too (app/plugins/maintenance.ts, error.vue).
// - `?smk_pass=end`: deletes the cookie, 302 to `/`.
// - `?smk_pass=<token>` while on: checked against the backend (GET /api/maintenance-pass/{token},
//   204 = valid); valid → cookie `smk_pass` (HttpOnly, SameSite=Lax, Path=/, 8 h, Secure on https)
//   and 302 to the same URL without the parameter; invalid → the maintenance page. While off, the
//   parameter is only stripped (302), so a stale link leaves no token in the address bar.
// - Otherwise a valid `smk_pass` cookie passes. Only definite answers (204 valid, 404 invalid) are
//   cached, in memory 60 s per token; 429/5xx/unreachable count as invalid for this request only.
//   The check carries the visitor's address as X-Forwarded-For (as proxy.ts does), so the backend's
//   per-IP limiter counts visitors, not this server.
// - Locked page requests get 503 + Retry-After 3600 + X-Robots-Tag noindex; app.vue renders the
//   standalone maintenance page from event.context.maintenance (the legal pages render as usual).
// - Settings unreadable (Umbraco down): the mode counts as off; the pages show their own error states.
// ponytail: /api/** stays open as §5.17 says, so the JSON the pages use (locations, content) is
// still public while the HTML is gated; upgrade path: gate the content/§5 routes the same way.
import type { MaintenanceState } from '#shared/maintenance'
import { isOpenPage } from '#shared/maintenance'

const NOT_A_PAGE =
  /^\/(?:api\/|umbraco(?:\/|$)|App_Plugins\/|media\/|_nuxt\/|favicon|brand\/|fonts\/|logo\.(?:png|webp)$|robots\.txt$)/i
const COOKIE = 'smk_pass'
const TOKEN = /^[A-Za-z0-9_-]{16,2048}$/ // Data Protection output is base64url
const TTL = 60_000

const checks = new Map<string, { ok: boolean; until: number }>()

async function validPass(event: Parameters<typeof getRequestURL>[0], token: string): Promise<boolean> {
  if (!TOKEN.test(token)) return false
  const now = Date.now()
  const hit = checks.get(token)
  if (hit && hit.until > now) return hit.ok
  let status = 0
  try {
    const res = await $fetch.raw(`${useRuntimeConfig(event).umbracoUrl}/api/maintenance-pass/${token}`, {
      headers: { 'x-forwarded-for': clientIp(event) },
      ignoreResponseError: true,
      retry: 0,
      timeout: 5000,
    })
    status = res.status
  } catch {
    status = 0 // backend unreachable: fail closed, the visitor sees the maintenance page
  }
  if (status !== 204 && status !== 404) return false // not definite: no cache, ask again next time
  if (checks.size > 1000) checks.clear()
  checks.set(token, { ok: status === 204, until: now + TTL })
  return status === 204
}

export default defineEventHandler(async (event) => {
  const path = event.path.split('?')[0] ?? '/'
  if (NOT_A_PAGE.test(path)) return
  const url = getRequestURL(event)
  const param = url.searchParams.get('smk_pass')

  if (param === 'end') {
    deleteCookie(event, COOKIE, { path: '/' })
    setResponseHeader(event, 'cache-control', 'no-store')
    return sendRedirect(event, '/', 302)
  }

  let on = false
  try {
    on = (await getSettings(event)).maintenanceMode
  } catch {
    on = false
  }

  if (param !== null) {
    url.searchParams.delete('smk_pass')
    const target = url.pathname + url.search
    if (!on) return sendRedirect(event, target, 302)
    if (await validPass(event, param)) {
      setCookie(event, COOKIE, param, {
        httpOnly: true,
        sameSite: 'lax',
        path: '/',
        maxAge: 28800,
        secure: getRequestProtocol(event) === 'https',
      })
      setResponseHeader(event, 'cache-control', 'no-store')
      return sendRedirect(event, target, 302)
    }
  }
  if (!on) return

  const cookie = param === null ? getCookie(event, COOKIE) : undefined
  const state: MaintenanceState = cookie && (await validPass(event, cookie)) ? 'pass' : 'locked'
  event.context.maintenance = state
  setResponseHeader(event, 'cache-control', 'no-store')
  // Nuxt's error render carries the failed page's URL in `url` (a legal page's error stays open).
  const page = path.startsWith('/__nuxt_error') ? String(getQuery(event).url ?? '').split('?')[0]! : path
  if (state === 'locked' && !isOpenPage(page)) {
    setResponseStatus(event, 503, 'Service Unavailable')
    setResponseHeader(event, 'retry-after', 3600)
    setResponseHeader(event, 'x-robots-tag', 'noindex')
  }
})
