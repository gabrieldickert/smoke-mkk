// Google Analytics 4 behind a consent banner (docs/PLAN.md §4.3 F44). Off unless the `settings`
// node's gaMeasurementId is a GA4 id (§4.3 "Rebuild"; was the build-time VITE_GA_MEASUREMENT_ID):
// otherwise nothing here touches Google, the consent banner and the footer link stay hidden, and
// every export is a no-op. Browser-only state: `initAnalytics` runs from the layout's onMounted, so
// the module-level values below are never set during SSR (no state shared between requests).
import { ref } from 'vue'

declare global {
  interface Window {
    dataLayer?: unknown[]
    gtag?: (...args: unknown[]) => void
  }
}

// The id as validated; null = GA off. Same rule as F44.
export const gaId = (raw: string | null | undefined) =>
  typeof raw === 'string' && /^G-[A-Z0-9]+$/.test(raw) ? raw : null

let GA_ID: string | null = null

// ponytail: the decision lives in localStorage["consent"] instead of the Pflichtenheft's
// `smk_consent` cookie, same 12-month lifetime; a server that needs to read it means a cookie.
const KEY = 'consent'
const MAX_AGE_MS = 365 * 24 * 60 * 60 * 1000

// true / false = the visitor's choice; null = none (or expired, malformed, storage blocked, GA off).
export function consent(): boolean | null {
  if (!GA_ID) return null
  try {
    const v = JSON.parse(localStorage.getItem(KEY) ?? 'null')
    const age = Date.now() - Date.parse(v?.at)
    return typeof v?.analytics === 'boolean' && age >= 0 && age < MAX_AGE_MS ? v.analytics : null
  } catch {
    return null
  }
}

// Banner visibility (ConsentBanner.vue): from the first client paint while there is no valid
// decision; the footer's `Cookie-Einstellungen` reopens it with the current choice. False on the
// server: the stored decision is only known in the browser, so the banner never flashes for a
// visitor who has already decided.
export const bannerOpen = ref(false)

let loaded = false

// Injects gtag.js once and configures it (Google Signals and ad personalisation off, 12-month cookie).
function load() {
  if (loaded || !GA_ID) return
  loaded = true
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

// Called once from the layout's onMounted with the settings node's id: a stored "yes" loads GA on
// every visit; no decision yet opens the banner.
export function initAnalytics(id: string | null) {
  GA_ID = id
  if (!GA_ID) return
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
  if (!GA_ID) return
  const before = consent()
  try {
    localStorage.setItem(KEY, JSON.stringify({ analytics, at: new Date().toISOString() }))
  } catch {
    // storage blocked: the choice holds for this page only, the banner asks again next visit
  }
  bannerOpen.value = false
  if (analytics) return load()
  if (before === true || loaded) {
    // Revoked: stop gtag, drop its cookies and reload, so no Google code stays in memory.
    ;(window as unknown as Record<string, boolean>)[`ga-disable-${GA_ID}`] = true
    deleteGaCookies()
    location.reload()
  }
}

// Custom events (§4.3 F44, §6 R4 L4): no free text, no personal data. No-op without consent and
// gtag. form_submit carries `{ form_kind }` only, sent after a successful post (FormShell.vue).
export function track(name: 'location_opened' | 'search' | 'form_submit', params: Record<string, string | number>) {
  if (loaded && consent() === true) window.gtag?.('event', name, params)
}

// The footer's `Cookie-Einstellungen` (§6 footer.consent): show the banner again.
export function openConsent() {
  bannerOpen.value = true
}
