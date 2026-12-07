// Forwards the §5 routes, the backoffice and the media files to Umbraco (docs/PLAN.md §4.0), in dev
// and production alike, to runtimeConfig.umbracoUrl (env NUXT_UMBRACO_URL, read per request).
// Not a `routeRules` proxy, which §4.3 names: route rules are fixed at build time, so the image
// built without NUXT_UMBRACO_URL would point at localhost:5000 in compose; and a `/api/**` rule
// would also swallow /api/_content/** (Nitro drops `proxy: false` on the narrower rule).
// Only the §5 paths are forwarded, so /api/_content/** stays with Nitro. §5.4 (R4): /api/forms/**
// (token, fault-locations, POST /api/forms/{kind}); /health/mail is for monitoring, not the browser.
const FORWARD = /^\/(?:api\/(?:(?:locations|search)(?:\?|$)|machines\/|forms\/)|umbraco(?:[/?]|$)|media\/)/

export default defineEventHandler((event) => {
  if (!FORWARD.test(event.path)) return
  // X-Forwarded-For = the socket peer's address, overwriting any incoming value so a client cannot
  // spoof it (PM, R-B4): the backend trusts this header from loopback/private proxies, so its K8
  // 5-per-IP rate limit counts per visitor instead of site-wide.
  const peer = getRequestIP(event) // without xForwardedFor: the socket address only
  return proxyRequest(event, useRuntimeConfig(event).umbracoUrl + event.path, {
    headers: { 'x-forwarded-for': peer ?? '' },
  })
})
