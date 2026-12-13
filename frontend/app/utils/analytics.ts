// Google Analytics 4 and the editor's own code (§5.11, R-F12) behind one consent banner (docs/PLAN.md
// §4.3 F44). Off unless the `settings` node has a GA4 id in gaMeasurementId (§4.3 "Rebuild") or a
// customScript: otherwise nothing here runs, the consent banner and the footer link stay hidden,
// and every export is a no-op. Either one alone is enough to ask. Browser-only state: `initAnalytics` runs from the layout's onMounted, so
// the module-level values below are never set during SSR (no state shared between requests).
import { ref } from 'vue'

declare global {
  interface Window {
    dataLayer?: unknown[]
    gtag?: (...args: unknown[]) => void
    SMOKE?: { vars: Record<string, string> }
  }
}

// The id as validated; null = GA off. Same rule as F44.
export const gaId = (raw: string | null | undefined) =>
  typeof raw === 'string' && /^G-[A-Z0-9]+$/.test(raw) ? raw : null

let GA_ID: string | null = null
// §5.11: the editor's code, injected after consent. null = none.
export interface CustomCode {
  vars: Record<string, string>
  script: string
}
let CUSTOM: CustomCode | null = null
const active = () => GA_ID !== null || CUSTOM !== null

// §5.17 L3 (R-F16): the decision is the first-party cookie `smk_consent` = granted | denied,
// Max-Age 12 months (the browser expires it), Path=/, SameSite=Lax, Secure on https.
const COOKIE = 'smk_consent'
const MAX_AGE_S = 365 * 24 * 60 * 60
const LEGACY_KEY = 'consent' // before R-F16: localStorage { analytics, at }

function readCookie(): boolean | null {
  for (const pair of document.cookie.split(';')) {
    const [name, value] = pair.trim().split('=')
    if (name === COOKIE) return value === 'granted' ? true : value === 'denied' ? false : null
  }
  return null
}

function writeCookie(analytics: boolean, maxAge = MAX_AGE_S) {
  const secure = location.protocol === 'https:' ? '; Secure' : ''
  document.cookie = `${COOKIE}=${analytics ? 'granted' : 'denied'}; Max-Age=${maxAge}; Path=/; SameSite=Lax${secure}`
}

// §5.17 L3: a pre-R-F16 localStorage decision moves into the cookie once (keeping the rest of its
// 12 months, not restarting them), then the key is removed. Expired or malformed: just removed.
function migrateLegacy() {
  try {
    const raw = localStorage.getItem(LEGACY_KEY)
    if (raw === null) return
    localStorage.removeItem(LEGACY_KEY)
    if (readCookie() !== null) return
    const v = JSON.parse(raw)
    const left = MAX_AGE_S - Math.floor((Date.now() - Date.parse(v?.at)) / 1000)
    if (typeof v?.analytics === 'boolean' && left > 0 && left <= MAX_AGE_S) writeCookie(v.analytics, left)
  } catch {
    // storage blocked or malformed JSON: nothing to move
  }
}

// true / false = the visitor's choice; null = none (or expired, malformed, nothing to ask for).
export function consent(): boolean | null {
  return active() ? readCookie() : null
}

// Banner visibility (ConsentBanner.vue): from the first client paint while there is no valid
// decision; the footer's `Cookie-Einstellungen` reopens it with the current choice. False on the
// server: the stored decision is only known in the browser, so the banner never flashes for a
// visitor who has already decided.
export const bannerOpen = ref(false)

let loaded = false

// After consent, once per full page load: GA (if configured), then the editor's code (§5.11).
function load() {
  if (loaded) return
  loaded = true
  if (GA_ID) loadGa(GA_ID)
  if (CUSTOM) loadCustom(CUSTOM)
}

// Inline <script> elements appended to <head>; the browser runs each as it is inserted, in order.
function inline(code: string) {
  const script = document.createElement('script')
  script.textContent = code
  document.head.append(script)
}

// JSON that is also safe inside a <script> element and as JS source: <, >, & and U+2028/9 escaped.
const SCRIPT_SAFE: Record<string, string> = {
  '<': '\\u003c',
  '>': '\\u003e',
  '&': '\\u0026',
  '\u2028': '\\u2028',
  '\u2029': '\\u2029',
}
const scriptJson = (v: unknown) => JSON.stringify(v).replace(/[<>&\u2028\u2029]/g, (c) => SCRIPT_SAFE[c]!)

// §5.11: window.SMOKE first, so the editor's code can read SMOKE.vars.NAME. Its errors stay its own:
// a throwing inline script does not stop this module.
function loadCustom({ vars, script }: CustomCode) {
  inline(`window.SMOKE = { vars: ${scriptJson(vars)} };`)
  inline(script)
}

// Injects gtag.js once and configures it (Google Signals and ad personalisation off, 12-month cookie).
function loadGa(GA_ID: string) {
  const dataLayer = (window.dataLayer ??= [])
  // gtag.js reads `arguments` objects from the dataLayer, not arrays: keep the classic function.
  window.gtag = function () {
    dataLayer.push(arguments)
  }
  window.gtag('js', new Date())
  window.gtag('config', GA_ID, {
    allow_google_signals: false,
    allow_ad_personalization_signals: false,
    cookie_expires: 31536000,
  })
  const script = document.createElement('script')
  script.async = true
  script.src = `https://www.googletagmanager.com/gtag/js?id=${GA_ID}`
  document.head.append(script)
}

// Called once from the layout's onMounted with the settings node's id and custom code: a stored
// "yes" loads them on every visit; no decision yet opens the banner.
export function initAnalytics(id: string | null, custom: CustomCode | null = null) {
  GA_ID = id
  CUSTOM = custom
  migrateLegacy()
  if (!active()) return
  const c = consent()
  if (c === true) load()
  bannerOpen.value = c === null
}

// _ga and _ga_* on the current host and every parent domain (GA's "auto" cookie domain is the
// highest one it may set), path /.
function deleteGaCookies() {
  const labels = location.hostname.split('.')
  const domains = [''] // no Domain attribute = the current host only
  for (let i = 0; i < labels.length - 1; i++) domains.push(`; domain=${labels.slice(i).join('.')}`)
  for (const pair of document.cookie.split(';')) {
    const name = pair.split('=')[0]?.trim() ?? ''
    if (name !== '_ga' && !name.startsWith('_ga_')) continue
    for (const d of domains) document.cookie = `${name}=; max-age=0; path=/${d}`
  }
}

export function setConsent(analytics: boolean) {
  if (!active()) return
  const before = consent()
  writeCookie(analytics) // cookies blocked: the choice holds for this page only, the banner asks again
  bannerOpen.value = false
  if (analytics) return load()
  if (before === true || loaded) {
    // Revoked: stop gtag, drop its cookies and reload, so neither Google's nor the editor's code
    // stays in memory. The editor's code cleans up nothing of its own; its cookies are its business.
    if (GA_ID) (window as unknown as Record<string, boolean>)[`ga-disable-${GA_ID}`] = true
    deleteGaCookies()
    location.reload()
  }
}

// Custom events (§4.3 F44, §6 R4 L4): no free text, no personal data. No-op without consent and
// gtag. form_submitted carries `{ form }` (partner · wholesale · contact · application, §5.13 L4;
// product_wish, §5.17 B12) only, sent after a successful post (FormShell.vue, ProductWishes.vue).
export function track(name: 'location_opened' | 'search' | 'form_submitted', params: Record<string, string | number>) {
  if (loaded && GA_ID && consent() === true) window.gtag?.('event', name, params)
}

// The footer's `Cookie-Einstellungen` (§6 footer.consent): show the banner again.
export function openConsent() {
  bannerOpen.value = true
}
