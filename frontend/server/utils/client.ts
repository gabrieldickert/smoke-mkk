import type { H3Event } from 'h3'

// The client's address for X-Forwarded-For (proxy.ts, R-B4; the maintenance pass check, R-F22).
// trustProxy (NUXT_TRUST_PROXY, §4.4 "Caddy in front") is set only in compose, where `web`
// publishes no port and only Caddy reaches it: then the first X-Forwarded-For entry is Caddy's
// client. Otherwise (dev :5190 is reachable directly) the socket address.
// `=== true`: Nitro parses the env value with destr, "false" -> false, but "yes"/"1" stay truthy.
export const trustsProxy = (event: H3Event) => useRuntimeConfig(event).trustProxy === true
export const clientIp = (event: H3Event) => getRequestIP(event, { xForwardedFor: trustsProxy(event) }) ?? ''
