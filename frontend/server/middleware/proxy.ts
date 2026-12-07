// Forwards the §5 routes, the backoffice and the media files to Umbraco (docs/PLAN.md §4.0), in dev
// and production alike, to runtimeConfig.umbracoUrl (env NUXT_UMBRACO_URL, read per request).
// Not a `routeRules` proxy, which §4.3 names: route rules are fixed at build time, so the image
// built without NUXT_UMBRACO_URL would point at localhost:5000 in compose; and a `/api/**` rule
// would also swallow /api/_content/** (Nitro drops `proxy: false` on the narrower rule).
// Only the §5 paths are forwarded, so /api/_content/** stays with Nitro.
const FORWARD = /^\/(?:api\/(?:(?:locations|search)(?:\?|$)|machines\/)|umbraco(?:[/?]|$)|media\/)/

export default defineEventHandler((event) => {
  if (!FORWARD.test(event.path)) return
  return proxyRequest(event, useRuntimeConfig(event).umbracoUrl + event.path)
})
