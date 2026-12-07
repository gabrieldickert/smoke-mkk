// §5.5 preview entry and exit (R-F5) for page requests. `?preview={token}`: a valid token becomes the
// `smk_preview` cookie (HttpOnly, SameSite=Lax, Path=/, Max-Age = exp − now, Secure on https); an
// invalid or expired one sets nothing. `?preview=off` deletes the cookie. Every case answers 302 to
// the same URL without the parameter, so the token does not stay in the address bar or the history.
// While the cookie is valid, page responses are `no-store` (they carry drafts).
// The proxied paths (server/middleware/proxy.ts), the Nitro content routes (which mark themselves,
// umbraco.ts) and Nuxt's own assets are left alone, so this file's order against proxy.ts does not
// matter.
const NOT_A_PAGE = /^\/(?:api\/|umbraco(?:[/?]|$)|media\/|_nuxt\/|__nuxt)/

export default defineEventHandler((event) => {
  if (NOT_A_PAGE.test(event.path)) return
  const url = getRequestURL(event)
  if (!url.searchParams.has('preview')) {
    if (isPreview(event)) setResponseHeader(event, 'cache-control', 'no-store')
    return
  }
  const token = url.searchParams.get('preview') ?? ''
  url.searchParams.delete('preview')
  if (token === 'off') {
    deleteCookie(event, PREVIEW_COOKIE, { path: '/' })
  } else {
    const now = Math.floor(Date.now() / 1000)
    const exp = verifyPreviewToken(token, useRuntimeConfig(event).deliveryApiKey, now)
    if (exp !== null) {
      setCookie(event, PREVIEW_COOKIE, token, {
        httpOnly: true,
        sameSite: 'lax',
        path: '/',
        maxAge: exp - now,
        secure: getRequestProtocol(event) === 'https',
      })
    }
  }
  setResponseHeader(event, 'cache-control', 'no-store')
  return sendRedirect(event, url.pathname + url.search, 302)
})
