// Google Analytics 4 behind a consent banner (docs/PLAN.md §4.3 F44). Off unless the build-time env
// VITE_GA_MEASUREMENT_ID is a GA4 id: otherwise nothing here touches Google, the consent banner
// and the footer link stay hidden, and every export is a no-op.
import { ref } from 'vue'

declare global {
  interface Window {
    dataLayer?: unknown[]
    gtag?: (...args: unknown[]) => void
  }
}

const raw = import.meta.env.VITE_GA_MEASUREMENT_ID
export const GA_ID = typeof raw === 'string' && /^G-[A-Z0-9]+$/.test(raw) ? raw : null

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

// Banner visibility (ConsentBanner.vue): from the first paint while there is no valid decision;
// the footer's `Cookie-Einstellungen` reopens it with the current choice.
export const bannerOpen = ref(GA_ID !== null && consent() === null)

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

// Called once from App.vue: a stored "yes" loads GA on every visit.
export function startAnalytics() {
  if (consent() === true) load()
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

// Custom events (§4.3 F44): no free text, no personal data. No-op without consent and gtag.
export function track(name: 'location_opened' | 'search', params: Record<string, string | number>) {
  if (loaded && consent() === true) window.gtag?.('event', name, params)
}

// The footer's `Cookie-Einstellungen` (§6 footer.consent): show the banner again.
export function openConsent() {
  bannerOpen.value = true
}
