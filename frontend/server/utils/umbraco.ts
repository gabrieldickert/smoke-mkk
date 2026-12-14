// Umbraco Content Delivery API, server-side only (docs/PLAN.md §5.1 "Delivery API use"). The key
// lives in runtimeConfig.deliveryApiKey (env NUXT_DELIVERY_API_KEY), goes out only in the Api-Key
// header of these server requests and is never logged, returned or put in a URL. Only the §5.1
// aliases the site renders are read; everything else in the response is dropped here, so the
// browser gets no more than it shows (stockLowPercent and staleMinutes stay on the server).

import type { H3Event } from 'h3'
import type {
  BannerContent,
  CategoryFlags,
  FormPageContent,
  HomeContent,
  HomeSection,
  PageSection,
  JobContent,
  LegalContent,
  MediaImage,
  NavLink,
  PageContent,
  SettingsContent,
} from '#shared/types/content'

type Props = Record<string, unknown>
interface Item {
  id?: string
  name?: string
  contentType?: string
  route?: { path?: unknown } | null
  properties?: Props
}

const str = (v: unknown) => (typeof v === 'string' ? v : '')
const strings = (v: unknown) => (Array.isArray(v) ? v.filter((s): s is string => typeof s === 'string' && s !== '') : [])
// A single-choice Dropdown arrives as a string, or as a one-item array depending on its config.
const choice = (v: unknown) => str(Array.isArray(v) ? v[0] : v)

// preview (§5.5): `Preview: true` makes Umbraco answer with the latest draft of each node.
async function delivery<T>(path: string, preview = false): Promise<T> {
  const { umbracoUrl, deliveryApiKey } = useRuntimeConfig()
  return await $fetch<T>(`${umbracoUrl}/umbraco/delivery/api/v2/content${path}`, {
    headers: { 'Api-Key': deliveryApiKey, Accept: 'application/json', ...(preview ? { Preview: 'true' } : {}) },
    timeout: 5000,
    retry: 0,
  })
}

// Block List items (machineSlides, §5.6 sections): `{ content: { contentType, properties } }`.
const blockItems = (v: unknown) => (v as { items?: { content?: Item }[] } | null)?.items ?? []

// §5.6: one mapper per element type, each reading today's aliases (§5.1).
const SECTION_MAPPERS: { [T in HomeSection['type']]: (p: Props, id: string) => Extract<HomeSection, { type: T }> } = {
  homeHeroSection: (p) => ({ type: 'homeHeroSection', heroKicker: str(p.heroKicker), heroLogoAlt: str(p.heroLogoAlt) }),
  homeSliderSection: (p) => ({
    type: 'homeSliderSection',
    sliderLead: str(p.sliderLead),
    sliderWords: strings(p.sliderWords),
    sliderTail: str(p.sliderTail),
    heroLead: str(p.heroLead),
    heroCta: str(p.heroCta),
  }),
  homeUspSection: (p) => ({
    type: 'homeUspSection',
    uspTitle: str(p.uspTitle),
    uspLead: str(p.uspLead),
    uspItems: strings(p.uspItems),
  }),
  homeMachinesSection: (p) => ({
    type: 'homeMachinesSection',
    insideTitle: str(p.insideTitle),
    insideLead: str(p.insideLead),
    machineSlides: blockItems(p.machineSlides).map((b) => {
      const s = b.content?.properties ?? {}
      return { color: choice(s.color), title: str(s.title), lead: str(s.lead) }
    }),
  }),
  homeLocationsSection: (p) => ({
    type: 'homeLocationsSection',
    locationsTitle: str(p.locationsTitle),
    locationsKicker: str(p.locationsKicker),
    locationsLead: str(p.locationsLead),
  }),
  homeWishSection: (p) => ({ type: 'homeWishSection', wishTitle: str(p.wishTitle), wishLead: str(p.wishLead) }),
  // §5.6 R-F17 part 2: the free section. Rich text as on content pages (`markup`, trusted editor
  // HTML); image as the banner's (site-relative /media only) with the media item's name as alt (PM
  // 2026-12-14: no alt property on media); the button needs a name (it is the button text).
  homeTextSection: (p, id) => {
    const img = (Array.isArray(p.textImage) ? p.textImage[0] : null) as Media | null
    const link = firstLink(p.textLink, true)
    return {
      type: 'homeTextSection',
      id,
      kicker: str(p.textKicker).trim(),
      title: str(p.textTitle).trim(),
      bodyHtml: str((p.textBody as { markup?: unknown } | null)?.markup),
      image: img?.url?.startsWith('/') ? { url: img.url, alt: str(img.name).trim() } : null,
      link: link?.title ? link : null,
    }
  },
}

// §5.6 rules: editor order; `active === false` skipped (missing counts as on); only the first block
// of each type, except homeTextSection, which repeats (R-F17 part 2); unknown element types skipped. homeLocationsSection has no `active`, so it is never
// skipped. A missing homeLocationsSection is the page's to add (it renders at the end, §6 fallbacks).
function mapSections(blocks: Item[]): HomeSection[] {
  const seen = new Set<string>()
  const out: HomeSection[] = []
  for (const [i, { id, contentType, properties: p = {} }] of blocks.entries()) {
    if (!contentType || !Object.hasOwn(SECTION_MAPPERS, contentType) || seen.has(contentType)) continue
    if (contentType !== 'homeTextSection') seen.add(contentType)
    if (p.active === false) continue
    out.push(SECTION_MAPPERS[contentType as HomeSection['type']](p, id || `block-${i}`))
  }
  return out
}

const isPageSection = (s: HomeSection): s is PageSection => s.type === 'homeTextSection' || s.type === 'homeWishSection'

function mapHome(item: Item): HomeContent {
  const p = item.properties ?? {}
  return {
    metaTitle: str(p.metaTitle),
    metaDescription: str(p.metaDescription),
    sections: mapSections(blockItems(p.sections).map((b) => b.content ?? {})),
  }
}

// §5.10 "Change 2026-12-13": the menus come from the published children of home (one level, §5.10),
// in tree order. Only contentPage/formPage carry `showIn` (Checkbox list "Header"/"Footer"; unticked
// arrives as null, legalPage has none). title = node name, href = route path without its trailing
// slash, never a new tab. The header takes the first 3.
const NAV_TYPES = new Set(['contentPage', 'formPage'])

function mapNav(children: Item[], flag: 'Header' | 'Footer'): NavLink[] {
  const out: NavLink[] = []
  for (const c of children) {
    const path = c.route?.path
    const title = str(c.name).trim()
    if (!NAV_TYPES.has(c.contentType ?? '') || !strings(c.properties?.showIn).includes(flag)) continue
    if (typeof path !== 'string' || !path.startsWith('/') || !title) continue
    out.push({ title, href: path.replace(/(.)\/$/, '$1'), newTab: false })
  }
  return out
}

// §5.11 (R-F12): the backend validates on save (R-B19); this re-checks with the same rules and drops
// invalid lines silently, so a value that slipped past (or an older save) never reaches a page or the
// CSP. One entry per line, trimmed, empty lines skipped. null and "" alike mean none.
const lines = (v: unknown) => str(v).split('\n').map((l) => l.trim()).filter(Boolean)
const VAR_NAME = /^[A-Z][A-Z0-9_]{0,39}$/
const SCRIPT_HOST = /^(\*\.)?([a-z0-9-]+\.)+[a-z]{2,}$/
const SCRIPT_MAX = 20000

function scriptVars(raw: unknown, gaMeasurementId: string): Record<string, string> {
  const vars: Record<string, string> = {}
  for (const line of lines(raw)) {
    const at = line.indexOf('=')
    if (at < 0) continue
    const name = line.slice(0, at).trim()
    const value = line.slice(at + 1).trim()
    if (VAR_NAME.test(name) && value.length <= 200) vars[name] = value
  }
  // "GA_ID steht automatisch bereit" — unless the editor set GA_ID themselves.
  if (!('GA_ID' in vars) && gaMeasurementId && gaMeasurementId.length <= 200) vars.GA_ID = gaMeasurementId
  return vars
}

// Server-only extra: the hosts go into the CSP (server/middleware/csp.ts), not to the browser
// (the content route strips them).
export type ServerSettings = SettingsContent & { scriptDomains: string[] }

// §5.17 R-F18: Eye Dropper Color Picker values; only `#RRGGBB` passes (it goes into a <style>
// block), anything else counts as unset (the CI default stays).
const HEX = /^#[0-9a-f]{6}$/i
const hex = (v: unknown) => (typeof v === 'string' && HEX.test(v.trim()) ? v.trim() : null)
// R-F22 (security audit Low): all go into an href (Instagram and TikTok links, `mailto:`), so only an https URL
// and a plain address pass; anything else renders as unset (no link).
const HTTPS_URL = /^https:\/\/[^\s]+$/i
const EMAIL = /^[\w.+-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}$/i
const match = (v: unknown, re: RegExp) => (re.test(str(v).trim()) ? str(v).trim() : '')

function mapSettings(item: Item | undefined, children: Item[]): ServerSettings {
  const p = item?.properties ?? {}
  const ga = str(p.gaMeasurementId).trim()
  const script = str(p.customScript)
  return {
    instagramUrl: match(p.instagramUrl, HTTPS_URL),
    tiktokUrl: match(p.tiktokUrl, HTTPS_URL),
    contactEmail: match(p.contactEmail, EMAIL),
    footerClaim: str(p.footerClaim),
    gaMeasurementId: ga,
    // Unknown (no node, no value) counts as on: the 18+ question is the safe default.
    ageGateEnabled: p.ageGateEnabled !== false,
    headerLinks: mapNav(children, 'Header').slice(0, 3),
    footerLinks: mapNav(children, 'Footer'),
    scriptVars: scriptVars(p.scriptVariables, ga),
    customScript: script.trim() && script.length <= SCRIPT_MAX ? script : '',
    scriptDomains: [...new Set(lines(p.scriptDomains).filter((h) => SCRIPT_HOST.test(h)))],
    // §5.17 R-F19: the gate (server/middleware/maintenance.ts) reads the switch; the page the text.
    maintenanceMode: p.maintenanceMode === true,
    maintenanceText: str(p.maintenanceText).trim(),
    colors: {
      accent: hex(p.colorAccent),
      second: hex(p.colorSecond),
      background: hex(p.colorBackground),
      card: hex(p.colorCard),
    },
  }
}

function mapLegal(item: Item): LegalContent {
  const p = item.properties ?? {}
  return { heading: str(p.heading), body: str((p.body as { markup?: unknown } | null)?.markup) }
}

// §5.3 banner. Link (Multi URL Picker, max 1): external links carry `url`, content links `route.path`,
// media links `url`; `queryString` (with its `?`/`#`) is appended. Only http(s), mailto, tel and
// site-relative targets pass, so a stray `javascript:` never reaches an href. Image (Media Picker):
// the first item's site-relative `/media/...` URL (proxied to Umbraco) with its pixel size, which
// reserves the box before the file loads.
// ponytail: the original file, not a crop — Umbraco refuses unsigned resize commands (HMAC, §5.2), and
// the Delivery API has no signed crop URL; a large upload costs its full size for a 32 px strip. Upgrade
// path: the backend adds a signed `GetCropUrl(height: 64, furtherOptions: "&format=webp")` (contract).
interface Link {
  title?: string | null
  url?: string | null
  queryString?: string | null
  target?: string | null
  linkType?: string | null
  route?: { path?: string } | null
}
interface Media {
  name?: string
  url?: string
  width?: number
  height?: number
}
// R-F22: `/\` too, which browsers read as `//` (protocol-relative, another host).
const SAFE_HREF = /^(?:https?:\/\/|mailto:|tel:|\/(?![/\\]))/i

// §5.17 A3 (R-F16): `location` is a single-node Content Picker, null or a 0–1 item array; with
// `expand=properties[location]` the item carries its own properties, and with them the slug.
// The first link of a Multi URL Picker (max 1) with a safe href, or null. title = the link's name.
// navStyle (R-F17 part 2, PM 2026-12-14): Content links take route.path without its trailing slash
// as the nav links do; the rest take url. Without it, the banner's rule as before (url, else path).
function firstLink(v: unknown, navStyle = false): NavLink | null {
  const l = (Array.isArray(v) ? v[0] : null) as Link | null
  const base = !l
    ? ''
    : navStyle && l.linkType === 'Content'
      ? str(l.route?.path).replace(/(.)\/$/, '$1')
      : l.url || l.route?.path || ''
  const href = l ? `${base}${l.queryString ?? ''}` : ''
  return l && SAFE_HREF.test(href) ? { title: str(l.title).trim(), href, newTab: l.target === '_blank' } : null
}

function mapBanner(item: Item): BannerContent {
  const p = item.properties ?? {}
  const l = firstLink(p.link)
  const loc = (Array.isArray(p.location) ? p.location[0] : null) as Item | null
  return {
    text: str(p.text).trim(),
    link: l ? { href: l.href, newTab: l.newTab } : null,
    image: media(p.image),
    locationSlug: str(loc?.properties?.slug).trim() || null,
  }
}

// Single-image Media Picker: an array `[{ url, width, height, … }]` or null. The first item's
// site-relative `/media/...` URL with its pixel size, or null.
function media(v: unknown): MediaImage | null {
  const m = (Array.isArray(v) ? v[0] : null) as Media | null
  return m?.url?.startsWith('/') && m.width && m.height ? { url: m.url, width: m.width, height: m.height } : null
}

// §5.1: cached for 60 s at most, so a published edit shows within a minute. swr off: after 60 s
// the next request waits for fresh content instead of being served the stale copy once more.
// A failed read throws (502 from the route) and is not cached.
const cache = { maxAge: 60, swr: false }

// Every reader takes the request's event first. §5.5: while the request carries a valid preview
// cookie (preview.ts), the read bypasses the cache, asks for drafts and marks the response no-store;
// everyone else gets the cached published read, as before. Drafts never enter the cache.
function reader<A extends string[], R>(
  name: string,
  getKey: (...args: A) => string,
  read: (preview: boolean, ...args: A) => Promise<R>,
) {
  const published = defineCachedFunction((...args: A) => read(false, ...args), { ...cache, name, getKey })
  return (event: H3Event, ...args: A): Promise<R> => {
    if (!isPreview(event)) return published(...args)
    setResponseHeader(event, 'cache-control', 'no-store')
    return read(true, ...args)
  }
}

export const getHome = reader('content-home', () => 'home', async (preview) =>
  mapHome(await delivery<Item>('/item/', preview)),
)

// Settings and the menu pages (§5.10) in one cached read. take=100: the Delivery API pages at 10 by
// default, and home already has 7 children.
export const getSettings = reader('content-settings', () => 'settings', async (preview) => {
  const [settings, children] = await Promise.all([
    delivery<{ items?: Item[] }>('/?filter=contentType:settings&take=1', preview),
    delivery<{ items?: Item[] }>('/?fetch=children:/&sort=sortOrder:asc&take=100', preview),
  ])
  return mapSettings(settings.items?.[0], children.items ?? [])
})

export const getLegal = reader('content-legal', (slug: 'impressum' | 'datenschutz') => slug, async (preview, slug) =>
  mapLegal(await delivery<Item>(`/item/${slug}`, preview)),
)

// §5.3: Umbraco returns only what is published now, so the A3 schedule needs no code here.
// §5.17 (R-F16): every published banner with text, in sort order — the header strip takes the first
// one without a location, a location's detail panel the first one for its slug. take=20, not 1: the
// L5 showInBanner gate drops items on the Delivery API side while `total` still counts them, so the
// first page can hold fewer items than asked for.
export const getBanner = reader('content-banner', () => 'banner', async (preview) =>
  ((await delivery<{ items?: Item[] }>(
    '/?filter=contentType:banner&sort=sortOrder:asc&take=20&expand=properties[location]',
    preview,
  )).items ?? [])
    .map(mapBanner)
    .filter((b) => b.text !== ''),
)

// §5.17 L5 (R-F16): the category switches the site itself needs — allowWish gates the product-wish
// section, inMetadata picks the names for the home page's JSON-LD. name = the node's display name.
export const getCategories = reader('content-categories', () => 'categories', async (preview) =>
  ((await delivery<{ items?: Item[] }>('/?filter=contentType:category&sort=sortOrder:asc&take=20', preview)).items ?? [])
    .map((c): CategoryFlags => ({
      name: str(c.properties?.name).trim() || str(c.name).trim(),
      allowWish: c.properties?.allowWish === true,
      inMetadata: c.properties?.inMetadata === true,
    }))
    .filter((c) => c.name !== ''),
)

// §5.10 one node by route, answered by type: a formPage (§5.4: /standortpartner/, /grosshandel/,
// /kontakt/, /karriere/) or an editor contentPage. null for any other type, or a formPage without a
// known formKind: the page then answers 404. A missing node throws (Delivery API 404), and the
// route turns that into 404 as well.
const FORM_KINDS = ['partner', 'wholesale', 'contact', 'application'] as const

function mapPage(item: Item): PageContent | null {
  if (item.contentType === 'contentPage') {
    const p = item.properties ?? {}
    return {
      contentType: 'contentPage',
      heading: str(item.name),
      body: str((p.body as { markup?: unknown } | null)?.markup),
      // §5.10 page builder (R-F24): the home rules (mapSections), only the two page block types.
      sections: mapSections(blockItems(p.sections).map((b) => b.content ?? {})).filter(isPageSection),
      metaTitle: str(p.metaTitle).trim(),
      metaDescription: str(p.metaDescription).trim(),
      shareImage: media(p.shareImage),
    }
  }
  const form = mapFormPage(item)
  return form && { contentType: 'formPage', ...form }
}

function mapFormPage(item: Item): FormPageContent | null {
  if (item.contentType !== 'formPage') return null
  const p = item.properties ?? {}
  const formKind = choice(p.formKind) as FormPageContent['formKind']
  if (!FORM_KINDS.includes(formKind)) return null
  return {
    heading: str(p.heading),
    intro: str((p.intro as { markup?: unknown } | null)?.markup),
    formKind,
    metaDescription: str(p.metaDescription),
    shareImage: media(p.shareImage),
  }
}

export const getPage = reader('content-page', (slug: string) => slug, async (preview, slug) =>
  mapPage(await delivery<Item>(`/item/${slug}`, preview)),
)

// §5.4 jobs for /karriere/: published (Umbraco's schedule), then `active` true, in backoffice order.
// In preview, drafts of jobs count too (still only the active ones).
function mapJob(item: Item): JobContent | null {
  const p = item.properties ?? {}
  if (p.active !== true || typeof item.id !== 'string') return null
  return {
    id: item.id,
    title: str(item.name),
    place: str(p.place),
    scope: str(p.scope),
    body: str((p.body as { markup?: unknown } | null)?.markup),
  }
}

export const getJobs = reader('content-jobs', () => 'jobs', async (preview) =>
  ((await delivery<{ items?: Item[] }>('/?filter=contentType:job&sort=sortOrder:asc&take=50', preview)).items ?? [])
    .map(mapJob)
    .filter((j): j is JobContent => j !== null),
)
