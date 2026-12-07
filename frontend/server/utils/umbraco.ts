// Umbraco Content Delivery API, server-side only (docs/PLAN.md §5.1 "Delivery API use"). The key
// lives in runtimeConfig.deliveryApiKey (env NUXT_DELIVERY_API_KEY), goes out only in the Api-Key
// header of these server requests and is never logged, returned or put in a URL. Only the §5.1
// aliases the site renders are read; everything else in the response is dropped here, so the
// browser gets no more than it shows (stockLowPercent and staleMinutes stay on the server).

import type { HomeContent, LegalContent, SettingsContent } from '#shared/types/content'

type Props = Record<string, unknown>
interface Item {
  properties?: Props
}

const str = (v: unknown) => (typeof v === 'string' ? v : '')
const strings = (v: unknown) => (Array.isArray(v) ? v.filter((s): s is string => typeof s === 'string' && s !== '') : [])
// A single-choice Dropdown arrives as a string, or as a one-item array depending on its config.
const choice = (v: unknown) => str(Array.isArray(v) ? v[0] : v)

async function delivery<T>(path: string): Promise<T> {
  const { umbracoUrl, deliveryApiKey } = useRuntimeConfig()
  return await $fetch<T>(`${umbracoUrl}/umbraco/delivery/api/v2/content${path}`, {
    headers: { 'Api-Key': deliveryApiKey, Accept: 'application/json' },
    timeout: 5000,
    retry: 0,
  })
}

function mapHome(item: Item): HomeContent {
  const p = item.properties ?? {}
  const blocks = (p.machineSlides as { items?: { content?: Item }[] } | null)?.items ?? []
  return {
    metaTitle: str(p.metaTitle),
    metaDescription: str(p.metaDescription),
    heroKicker: str(p.heroKicker),
    heroLogoAlt: str(p.heroLogoAlt),
    sliderLead: str(p.sliderLead),
    sliderTail: str(p.sliderTail),
    sliderWords: strings(p.sliderWords),
    heroLead: str(p.heroLead),
    heroCta: str(p.heroCta),
    uspTitle: str(p.uspTitle),
    uspLead: str(p.uspLead),
    uspItems: strings(p.uspItems),
    insideTitle: str(p.insideTitle),
    insideLead: str(p.insideLead),
    machineSlides: blocks.map((b) => {
      const s = b.content?.properties ?? {}
      return { color: choice(s.color), title: str(s.title), lead: str(s.lead) }
    }),
    locationsTitle: str(p.locationsTitle),
    locationsKicker: str(p.locationsKicker),
    locationsLead: str(p.locationsLead),
  }
}

function mapSettings(item: Item | undefined): SettingsContent {
  const p = item?.properties ?? {}
  return {
    instagramUrl: str(p.instagramUrl),
    contactEmail: str(p.contactEmail),
    footerClaim: str(p.footerClaim),
    gaMeasurementId: str(p.gaMeasurementId).trim(),
    // Unknown (no node, no value) counts as on: the 18+ question is the safe default.
    ageGateEnabled: p.ageGateEnabled !== false,
  }
}

function mapLegal(item: Item): LegalContent {
  const p = item.properties ?? {}
  return { heading: str(p.heading), body: str((p.body as { markup?: unknown } | null)?.markup) }
}

// §5.1: cached for 60 s at most, so a published edit shows within a minute. swr off: after 60 s
// the next request waits for fresh content instead of being served the stale copy once more.
// A failed read throws (502 from the route) and is not cached.
const cache = { maxAge: 60, swr: false }

export const getHome = defineCachedFunction(async () => mapHome(await delivery<Item>('/item/')), {
  ...cache,
  name: 'content-home',
  getKey: () => 'home',
})

export const getSettings = defineCachedFunction(
  async () =>
    mapSettings((await delivery<{ items?: Item[] }>('/?filter=contentType:settings&take=1')).items?.[0]),
  { ...cache, name: 'content-settings', getKey: () => 'settings' },
)

export const getLegal = defineCachedFunction(
  async (slug: 'impressum' | 'datenschutz') => mapLegal(await delivery<Item>(`/item/${slug}`)),
  { ...cache, name: 'content-legal', getKey: (slug: string) => slug },
)
