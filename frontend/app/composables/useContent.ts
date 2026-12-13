// Page texts from Umbraco via the Nitro content route (server/api/_content, docs/PLAN.md §5.1).
// Fetched during SSR and shipped in the payload; on client navigation the browser asks Nitro, never
// /umbraco/delivery. One key per node, so the layout and a page share a single request.
import type {
  BannerContent,
  CategoryFlags,
  HomeContent,
  JobContent,
  LegalContent,
  PreviewState,
  SettingsContent,
} from '#shared/types/content'

interface ContentTypes {
  home: HomeContent
  settings: SettingsContent
  impressum: LegalContent
  datenschutz: LegalContent
  banner: BannerContent[] // §5.17: all published banners, sort order
  jobs: JobContent[]
  categories: CategoryFlags[] // §5.17 L5
  preview: PreviewState // §5.5: whether this visitor sees drafts (the smk_preview cookie)
}

export function useContent<K extends keyof ContentTypes>(type: K) {
  // retry 0: during an Umbraco outage a retry only doubles the time the page waits for its 502.
  return useFetch<ContentTypes[K]>(`/api/_content/${type}`, { key: `content-${type}`, retry: 0 })
}
