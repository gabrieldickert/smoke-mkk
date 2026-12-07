// Preview of unpublished content (docs/PLAN.md §5.5, R-F5). The backoffice's "Speichern und Vorschau"
// opens `{SITE_URL}{path}?preview={exp}.{sig}`; server/middleware/preview.ts turns a valid token into
// the `smk_preview` cookie, and while that cookie is valid the Delivery API reads in umbraco.ts go
// uncached with `Preview: true`. No new secret: the HMAC key is DELIVERY_API_KEY, which only this
// server and Umbraco hold. The key never appears in a URL, a cookie or a response.
// The token functions take the key as an argument and use node:crypto only, so
// scripts/check-preview-token.mjs runs them with plain node.
import { createHmac, timingSafeEqual } from 'node:crypto'
import type { H3Event } from 'h3'

export const PREVIEW_COOKIE = 'smk_preview'

// sig = base64url without padding of HMAC-SHA256(key = UTF-8 of the key, message = "smk-preview:" + exp),
// over the exp string exactly as received (same rule as the backend's R-B6 provider).
function previewSig(exp: string, key: string) {
  return createHmac('sha256', key).update(`smk-preview:${exp}`, 'utf8').digest('base64url') // string key = its UTF-8
}

export function signPreviewToken(exp: number, key: string) {
  if (!key) throw new Error('preview key missing')
  return `${exp}.${previewSig(String(exp), key)}`
}

// The token's exp (Unix seconds) when the signature matches (constant-time) and exp > now, else null.
// exp is ASCII digits only (no sign, no space). An empty key never validates: an HMAC under "" is a
// signature anyone could make.
const utf8 = new TextEncoder()
const TOKEN = /^([0-9]{1,12})\.([A-Za-z0-9_-]{43})$/ // 43 = 32 HMAC bytes in base64url without padding
export function verifyPreviewToken(token: string, key: string, now = Math.floor(Date.now() / 1000)): number | null {
  const m = TOKEN.exec(token)
  if (!m || !key) return null
  const exp = Number(m[1])
  const given = utf8.encode(m[2]!)
  const expected = utf8.encode(previewSig(m[1]!, key))
  if (given.length !== expected.length || !timingSafeEqual(given, expected)) return null
  return exp > now ? exp : null
}

// True while this request carries a valid `smk_preview` cookie; checked once per request.
export function isPreview(event: H3Event): boolean {
  return (event.context.preview ??=
    verifyPreviewToken(getCookie(event, PREVIEW_COOKIE) ?? '', useRuntimeConfig(event).deliveryApiKey) !== null)
}
