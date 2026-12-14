// Forwards the §5 routes, the backoffice (incl. /App_Plugins/) and the media files to Umbraco (docs/PLAN.md §4.0), in dev
// and production alike, to runtimeConfig.umbracoUrl (env NUXT_UMBRACO_URL, read per request).
// Not a `routeRules` proxy, which §4.3 names: route rules are fixed at build time, so the image
// built without NUXT_UMBRACO_URL would point at localhost:5000 in compose; and a `/api/**` rule
// would also swallow /api/_content/** (Nitro drops `proxy: false` on the narrower rule).
// Only the §5 paths are forwarded, so /api/_content/** stays with Nitro. §5.4 (R4): /api/forms/**
// (token, fault-locations, POST /api/forms/{kind}); /health/mail is for monitoring, not the browser.
// §5.17 B12 (R-F16): /api/product-wishes and /api/product-wishes/{key}/vote. §5.17 R-F19:
// /api/maintenance-pass/{token} (the gate itself calls Umbraco directly).
const FORWARD = /^\/(?:api\/(?:(?:locations|search)(?:\?|$)|machines\/|forms\/|product-wishes(?:[/?]|$)|maintenance-pass\/)|umbraco(?:[/?]|$)|media\/|App_Plugins\/)/
// R-F21 (security audit 2026-12-14): refused with 404 before forwarding. Traversal (`..`, encoded
// dot, slash, backslash) in the path part only, since the backoffice sign-in carries %2F in its query
// (redirect_uri); and the Delivery API, which only Nitro reads, directly (server/utils/umbraco.ts).
const REFUSE_PATH = /\.\.|%2e|%2f|%5c/i
const REFUSE = /^\/umbraco\/delivery(?:[/?]|$)/i

export default defineEventHandler((event) => {
  if (!FORWARD.test(event.path)) return
  if (REFUSE.test(event.path) || REFUSE_PATH.test(event.path.split('?')[0]!)) {
    throw createError({ statusCode: 404 })
  }
  // X-Forwarded-For = the client's address, overwriting any incoming value so a client cannot
  // spoof it (PM, R-B4): the backend trusts this header from loopback/private proxies, so its K8
  // 5-per-IP rate limit counts per visitor instead of site-wide.
  // X-Forwarded-Host/-Proto = this request's own Host and scheme, also overwriting client values
  // (R-FX1): proxyRequest drops Host, so Umbraco saw its own address and refused the backoffice
  // sign-in redirect_uri for the public host; in compose `web` is the only way into /umbraco.
  // trustProxy (NUXT_TRUST_PROXY, §4.4 "Caddy in front") is set only in compose, where `web`
  // publishes no port and only Caddy reaches it: then client IP (first X-Forwarded-For entry) and
  // scheme are Caddy's. Otherwise (dev :5190 is reachable directly) the socket values.
  // `=== true`: Nitro parses the env value with destr, "false" -> false, but "yes"/"1" stay truthy.
  const { umbracoUrl, trustProxy } = useRuntimeConfig(event)
  const trust = trustProxy === true
  return proxyRequest(event, umbracoUrl + event.path, {
    headers: {
      'x-forwarded-for': getRequestIP(event, { xForwardedFor: trust }) ?? '',
      'x-forwarded-host': getRequestHost(event), // without xForwardedHost: the Host header
      // h3 reads X-Forwarded-Proto unless told `false` explicitly, so pass the flag either way.
      'x-forwarded-proto': getRequestProtocol(event, { xForwardedProto: trust }),
    },
    // Hand Umbraco's 3xx + Location (absolute, built from the forwarded host) to the browser unfollowed.
    fetchOptions: { redirect: 'manual' },
  })
})
