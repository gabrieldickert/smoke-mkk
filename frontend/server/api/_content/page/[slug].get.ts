// §5.10 (R-F8; replaces form/[slug] of R-F4): /api/_content/page/{slug} → the node at that route,
// answered by type: a formPage (§5.4) or an editor contentPage, each tagged with `contentType`; 404
// when there is none or the node is another type. The slug is checked before it goes into the
// Delivery API path. Same key rule as the other content reads: it never leaves the server.
const SLUG = /^[a-z0-9-]{1,60}$/

export default defineEventHandler(async (event) => {
  const slug = getRouterParam(event, 'slug') ?? ''
  if (!SLUG.test(slug)) throw createError({ statusCode: 404, statusMessage: 'Not Found' })
  let page
  try {
    page = await getPage(event, slug)
  } catch (e) {
    // Status only: the error object carries the request options (and with them the Api-Key header).
    const status = (e as { statusCode?: number; status?: number }).statusCode ?? (e as { status?: number }).status
    if (status !== 404) console.warn(`Delivery API read failed: page/${slug} (${status ?? (e as Error).name})`)
    throw createError({ statusCode: status === 404 ? 404 : 502, statusMessage: status === 404 ? 'Not Found' : 'Bad Gateway' })
  }
  if (!page) throw createError({ statusCode: 404, statusMessage: 'Not Found' })
  return page
})
