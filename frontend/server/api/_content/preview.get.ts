// §5.5 (R-F5): GET /api/_content/preview → { active } — whether this request carries a valid
// `smk_preview` cookie. The layout shows the preview badge from it (SSR forwards the cookie to this
// route). A static route, so it wins over [type].get.ts. Per visitor, so never cached.
import type { PreviewState } from '#shared/types/content'

export default defineEventHandler((event): PreviewState => {
  setResponseHeader(event, 'cache-control', 'no-store')
  return { active: isPreview(event) }
})
