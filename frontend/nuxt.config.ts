// Smoke MKK web (docs/PLAN.md §4.0, §4.3 "Rebuild (R-F1): Nuxt 4"). SSR on; page texts come from
// Umbraco's Delivery API on the server only (server/utils/umbraco.ts), the §5 routes, the backoffice
// and media are proxied to Umbraco (server/middleware/proxy.ts).
import tailwindcss from '@tailwindcss/vite'
import { strings } from './app/utils/strings'

// §6 html title / meta description: the defaults for every page; index.vue replaces them with the
// `home` node's metaTitle / metaDescription when Umbraco answers. The title lives in strings.ts,
// because the home page's hidden <h1> falls back to it as well (§5.6).
const TITLE = strings['html.title']
const DESCRIPTION =
  'Vapes, Drinks und Snacks aus dem Automaten, rund um die Uhr. Alle Standorte zwischen Rodgau und Fulda, mit Bestand auf der Karte.'

export default defineNuxtConfig({
  compatibilityDate: '2026-12-07',
  ssr: true,
  devtools: { enabled: false },
  telemetry: false,

  // leaflet.css first, as main.ts imported it in the alpha: main.css overrides some of its rules at
  // equal specificity (.leaflet-container background, .leaflet-bar a), so the order is the cascade.
  css: ['leaflet/dist/leaflet.css', '~/assets/main.css'],
  vite: { plugins: [tailwindcss()] },

  // Server-only (never in `public`): NUXT_UMBRACO_URL, NUXT_DELIVERY_API_KEY, NUXT_TRUST_PROXY.
  // trustProxy: take client IP and scheme from X-Forwarded-* (server/middleware/proxy.ts, §4.4
  // "Caddy in front"); set only in compose, behind Caddy.
  runtimeConfig: {
    umbracoUrl: 'http://localhost:5000',
    deliveryApiKey: '',
    trustProxy: false,
  },

  // NF4 security headers on every response (R-F2). CSP and HSTS come with Caddy (docs/PLAN.md §10).
  routeRules: {
    '/**': {
      headers: {
        'X-Content-Type-Options': 'nosniff',
        'Referrer-Policy': 'strict-origin-when-cross-origin',
        'X-Frame-Options': 'SAMEORIGIN',
        'Permissions-Policy': 'geolocation=(self), camera=(), microphone=(), payment=()',
      },
    },
    // R-F11: editors' shortcut — Umbraco 17's backoffice path is fixed at /umbraco and cannot move.
    '/admin': { redirect: { to: '/umbraco', statusCode: 302 } },
    '/admin/': { redirect: { to: '/umbraco', statusCode: 302 } },
  },

  app: {
    // The alpha's route fade (App.vue <Transition name="fade" mode="out-in">, main.css .fade-*).
    pageTransition: { name: 'fade', mode: 'out-in' },
    head: {
      htmlAttrs: { lang: 'de', class: 'dark' },
      title: TITLE,
      meta: [
        { name: 'description', content: DESCRIPTION },
        { property: 'og:type', content: 'website' },
        { property: 'og:locale', content: 'de_DE' },
        { property: 'og:site_name', content: 'SMOKE' },
        { property: 'og:title', content: TITLE },
        { property: 'og:description', content: DESCRIPTION },
        // ponytail: relative og:image; crawlers want an absolute URL — set the domain at deployment.
        { property: 'og:image', content: '/logo.png' },
        { name: 'twitter:card', content: 'summary' },
      ],
      link: [
        { rel: 'icon', href: '/favicon.svg', type: 'image/svg+xml' },
        { rel: 'apple-touch-icon', href: '/logo.png' },
        // CI fonts (§4.3 "Corporate identity"), self-hosted: no request to any font host.
        { rel: 'preload', href: '/fonts/anton-latin-400.woff2', as: 'font', type: 'font/woff2', crossorigin: '' },
        { rel: 'preload', href: '/fonts/figtree-latin-wght.woff2', as: 'font', type: 'font/woff2', crossorigin: '' },
      ],
      // Without JavaScript nothing covers or hides the server-rendered page: no smoke cover, and
      // the scroll reveals (motion-v's initial opacity 0) show their content.
      noscript: [{ innerHTML: '<style>.smoke-intro{display:none}.reveal{opacity:1!important;transform:none!important}</style>' }],
    },
  },
})
