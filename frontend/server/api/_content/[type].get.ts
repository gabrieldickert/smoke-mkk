// Page texts for the Vue app (docs/PLAN.md §4.3 "Rebuild", §5.1, §5.3, §5.4): /api/_content/{home|
// settings|impressum|datenschutz|banner|jobs}; the form pages have their own route (form/[slug]).
// Under /api/_content/ so it never collides with a §5 route; the proxy (server/middleware/proxy.ts)
// leaves this prefix alone. The Delivery API key never leaves the
// server: the browser only ever sees the mapped texts.
import type { H3Event } from 'h3'

const readers = {
  home: () => getHome(),
  settings: () => getSettings(),
  impressum: () => getLegal('impressum'),
  datenschutz: () => getLegal('datenschutz'),
  banner: () => getBanner(),
  jobs: () => getJobs(),
} as const

export default defineEventHandler(async (event: H3Event) => {
  const type = getRouterParam(event, 'type') as keyof typeof readers | undefined
  const read = type && Object.hasOwn(readers, type) ? readers[type] : null
  if (!read) throw createError({ statusCode: 404, statusMessage: 'Not Found' })
  try {
    return await read()
  } catch (e) {
    // Status only: the error object carries the request options (and with them the Api-Key header).
    const status = (e as { statusCode?: number; status?: number }).statusCode ?? (e as { status?: number }).status
    console.warn(`Delivery API read failed: ${type} (${status ?? (e as Error).name})`)
    throw createError({ statusCode: status === 404 ? 404 : 502, statusMessage: status === 404 ? 'Not Found' : 'Bad Gateway' })
  }
})
