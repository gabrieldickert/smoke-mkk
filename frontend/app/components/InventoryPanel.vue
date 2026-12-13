<script setup lang="ts">
import { AnimatePresence, motion, useReducedMotion } from 'motion-v'
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import {
  fetchInventory,
  fetchSearch,
  placeName,
  type Availability,
  type Category,
  type CategoryInfo,
  type Inventory,
  type InventoryItem,
  type Location,
  type SearchProduct,
  type SearchHit,
} from '~/utils/api'
import { track } from '~/utils/analytics'
import { fill, splitAt, strings as S } from '~/utils/strings'
import { groupHours, isOpenAt } from '~/utils/hours'

// docs/PLAN.md §4.3 F10 / F15: list of locations while none is selected; once one is, its header,
// the machine picker (2+ machines) and the picked machine's stock. This list is the text fallback
// for the map, server-rendered with the locations (R-F1, Pflichtenheft ST2). Ids in `select`, `distances` and `nearestId` are location ids; only the inventory
// fetch takes a machine id.
const props = defineProps<{
  locations: Location[]
  status: 'loading' | 'ready' | 'error'
  location: Location | null
  distances: Map<number, number> | null // km per location id, once the visitor's position is known
  nearestId: number | null
  geoState: 'idle' | 'locating' | 'ok' | 'failed' | 'denied' // the visitor's position request (pages/index.vue)
}>()
// locate: the geo.retry button (F27); pages/index.vue runs the CTA's locate(true), without its scroll.
const emit = defineEmits<{ select: [id: number | null]; locate: [] }>()

// §6 category.* — since R3 only the fallback when the response carries no name for a category (§6
// "New for R3"); names and order come from the inventory (§5.3).
const CATEGORY_LABEL: Record<Category, string> = {
  Vape: S['category.Vape'],
  Tobacco: S['category.Tobacco'],
  Accessory: S['category.Accessory'],
  Drink: S['category.Drink'],
  Snack: S['category.Snack'],
  Other: S['category.Other'],
}

// 1 for a sold-out item, else 0: sort key (sold out last) and the summary's filter. §5.3: null
// (the category hides availability) counts as not sold out.
const soldOut = (i: { availability: Availability | null }) => Number(i.availability === 'SoldOut')

// Case- and accent-insensitive key for both searches (place list, F10; detail filter, F32), the
// backend's search fold (§5.13 B10): lower-case, ä→ae, ö→oe, ü→ue, ß→ss, then the remaining marks
// stripped, so "kaese" finds Käse. NFC first, so a decomposed "ä" is folded the same way.
const UMLAUT: Record<string, string> = { ä: 'ae', ö: 'oe', ü: 'ue', ß: 'ss' }
const strip = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '')
const fold = (s: string) =>
  strip(s.normalize('NFC').toLowerCase().replace(/[äöüß]/g, (c) => UMLAUT[c]!)).trim()
// Haystack test: the folded query in the B10 fold of the text, or in its plain mark-stripped form,
// so the F10 promise "schluchtern finds Schlüchtern" keeps working next to "schluechtern".
const has = (text: string, q: string) =>
  fold(text).includes(q) || strip(text.normalize('NFC').toLowerCase()).includes(q)

const reduceMotion = useReducedMotion()
const state = ref<'idle' | 'loading' | 'error' | 'ready'>('idle')
const inventory = ref<Inventory | null>(null)
let controller: AbortController | null = null
const REFRESH_MS = 60_000 // B4, schedule() below
let refreshTimer: ReturnType<typeof setInterval> | undefined

// Product search hits (§4.3 F31, §5.2 B10): machine id → matching products with traffic light and
// price (sold out included), from the last completed `GET /api/search`; empty while the query is
// shorter than 2 characters. Declared before the machine watcher below, which reads it
// synchronously (immediate).
const hits = ref<SearchHit[]>([])
const hitMachines = computed(() => new Map(hits.value.map((h) => [h.machineId, h.products])))
// A hit that can be bought now (§5.2: "the frontend ranks machines with an available match first").
const inStock = (a: Availability | null) => a === 'Available' || a === 'Low'
const hasInStockHit = (machineId: number) =>
  !!hitMachines.value.get(machineId)?.some((p) => inStock(p.availability))

// Site photo (ST6, R-F2): hidden for good after an `error`, reset with every location change
// (the watcher below; declared first because that watcher runs immediately).
const sitePhotoFailed = ref(false)

// The picked machine (§4.3 F15): a new location preselects its first machine (API order, by label);
// with product hits (F31) the first of its machines with an in-stock hit, else with any hit.
const machineId = ref<number | null>(null)

// B9 (§5.13): a shared URL `?location=<slug>&machine=<id>&category=Drink,Snack`. pages/index.vue
// restores the location; the machine and chips wait here for it, are used once and ignored when
// they do not belong to it (unknown values ignored).
const route = useRoute()
const router = useRouter()
const queryText = (v: unknown) => (typeof v === 'string' ? v : '')
const sharedSlug = queryText(route.query.location)
let pendingMachine: number | null = Number(queryText(route.query.machine)) || null
let pendingChips: string[] | null = queryText(route.query.category).split(',').filter(Boolean)
if (!pendingChips.length || !sharedSlug) pendingChips = null

watch(
  () => props.location?.id,
  () => {
    const machines = props.location?.machines ?? []
    const restoring = !!props.location && props.location.slug === sharedSlug
    const shared = restoring ? machines.find((m) => m.id === pendingMachine) : undefined
    if (props.location) pendingMachine = null
    if (props.location && !restoring) pendingChips = null
    machineId.value =
      (shared ??
        machines.find((m) => hasInStockHit(m.id)) ??
        machines.find((m) => hitMachines.value.has(m.id)) ??
        machines[0])?.id ?? null
    sitePhotoFailed.value = false
    // F44: GA4 event (a no-op without consent); the slug only, nothing about the visitor.
    if (props.location) track('location_opened', { location: props.location.slug })
  },
  { immediate: true },
)
// §6 panel.machineFallback: "Automat {n}" (1-based) when a machine has no label.
const machineLabel = (label: string, index: number) =>
  label || fill(S['panel.machineFallback'], { n: index + 1 })
// Picker card per kiosk colour (F41): 112×186 WebPs cut from the F37 pictures, on the frame colour
// the F37 carousel uses for that machine (MachineTypes.vue `frame`, same tokens, same gradient).
// Any other label (Driving Range, Halfway House, none) gets a neutral Blue card with the label inside.
const CARD: Record<string, { slug: string; frame: string }> = {
  Pink: { slug: 'pink', frame: 'var(--primary)' },
  Gelb: { slug: 'gelb', frame: 'var(--kiosk-yellow)' },
  Grün: { slug: 'gruen', frame: 'var(--kiosk-green)' },
  Blau: { slug: 'blau', frame: 'var(--kiosk-blue)' },
  Bunt: {
    slug: 'bunt',
    frame:
      'linear-gradient(90deg, var(--logo-blue), var(--logo-purple), var(--logo-pink), var(--logo-yellow))',
  },
}
const card = (label: string) => {
  const c = CARD[label.normalize('NFC')]
  return c ? { src: `/brand/automat-${c.slug}-thumb.webp`, frame: c.frame } : null
}

// Photo of the picked machine (F28; only for machines without a coloured card since F46): §6 panel.photoAlt — "Foto vom Automaten {label} in {place}",
// without the label part when the machine has none (never the machineFallback text).
// `photoFailed` hides the <img> for good after an `error`; it resets with every machine change.
const photoFailed = ref(false)
const photo = computed(() => {
  const m = props.location?.machines.find((m) => m.id === machineId.value)
  // F46: a machine with a coloured F41 card needs no Vendon photo; the others keep it.
  if (!m?.pictureUrl || !props.location || photoFailed.value || card(m.label)) return null
  const place = placeName(props.location)
  const alt = m.label
    ? fill(S['panel.photoAlt'], { label: m.label, place })
    : fill(S['panel.photoAltNoLabel'], { place })
  return { url: m.pictureUrl, alt }
})

// §5.17 A3 (R-F16): the first published banner picked for this location, at the top of its details.
// Same request as the layout's header strip (shared useContent key, already loaded by it).
const { data: banners } = useContent('banner')
const locationBanner = computed(() => {
  const slug = props.location?.slug
  return (slug && (Array.isArray(banners.value) ? banners.value : []).find((b) => b.locationSlug === slug)) || null
})

// Site details (§5.2 ST4/ST6/ST8, §6 "New for R2"). Each is null when the editor left it empty, so
// a location without them renders no element and no gap. `?.`/`??`: an R1 backend omits the keys.
const sitePhoto = computed(() =>
  props.location?.photoUrl && !sitePhotoFailed.value
    ? { url: props.location.photoUrl, alt: fill(S['location.photoAlt'], { place: placeName(props.location) }) }
    : null,
)
// Plain text with line breaks (rendered with white-space: pre-line); CR LF folded to LF.
const note = computed(() => props.location?.note?.replace(/\r\n?/g, '\n').trim() || null)
const access = computed(() => {
  const a = props.location?.access
  const text = a?.text?.trim() || null
  if (a?.kind === 'Always') return S['access.always']
  if (a?.kind === 'OpeningHours')
    return text ? fill(S['access.openingHours'], { text }) : S['access.openingHoursNoText']
  if (a?.kind === 'Other') return text // §6 access.other: the editor's text as is
  return null
})

// §5.15 opening hours (R-F15): runs of days with the same times; null when the editor entered none
// (and on an older backend without the key). A closed run reads §6 hours.closed: the days in the
// first column, the template's remainder ("geschlossen") in the second.
const hours = computed(() => {
  const rows = props.location?.openingHours
  return rows?.length ? groupHours(rows) : null
})
const CLOSED_WORD = splitAt(S['hours.closed']).after.trim()
// Open now, client-only: `now` stays null during SSR and hydration (so neither renders the badge
// and nothing mismatches), is set on mount and ticks every 60 s.
const now = ref<Date | null>(null)
let clockTimer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  now.value = new Date()
  clockTimer = setInterval(() => (now.value = new Date()), 60_000)
})
const openNow = computed(() => {
  const rows = props.location?.openingHours
  return now.value && rows?.length ? isOpenAt(rows, now.value) : null
})

// §6 item.selection: "Nr. 12, 13"; null when Vendon gives no slot numbers (no badge).
const selection = (i: InventoryItem) =>
  i.selections?.length ? fill(S['item.selection'], { list: i.selections.join(', ') }) : null

// Category chips (B9, R-F2): `Alle` + one toggle per category. Multi-select; none selected = `Alle`
// pressed = every category. Combined with the text filter (AND). Per machine, cleared with `filter`
// below. R3 (§5.3): the chips are `inventory.categories` — the editors' names, their order, only the
// categories whose showFilter is on.
const chips = ref<Category[]>([])
const categories = computed<CategoryInfo[]>(() => {
  const inv = inventory.value
  if (!inv) return []
  if (inv.categories) return inv.categories
  // ponytail: an R2 backend sends no `categories` yet — derive them from the items with the §6
  // names; delete once no R2 backend runs.
  return [...new Set(inv.items.map((i) => i.category))].map((key) => ({ key, name: CATEGORY_LABEL[key] }))
})
// Display name of a category: the editor's (§5.3 CategoryInfo.name), else §6 category.*.
const categoryName = (c: Category) =>
  inventory.value?.categories?.find((x) => x.key === c)?.name || CATEGORY_LABEL[c] || c
const toggleChip = (c: Category) => {
  chips.value = chips.value.includes(c) ? chips.value.filter((x) => x !== c) : [...chips.value, c]
}

// Detail-view filter (§4.3 F32): folded substring on the item name, client-side only. Per machine —
// cleared below whenever `machineId` changes (another machine, another location, `panel.back`).
// The list view's place `query` is a separate ref and stays untouched.
const filter = ref('')

watch(
  machineId,
  async (id) => {
    controller?.abort()
    inventory.value = null
    photoFailed.value = false
    filter.value = ''
    chips.value = []
    if (id == null) {
      state.value = 'idle'
      schedule()
      return
    }
    state.value = 'loading'
    const c = (controller = new AbortController())
    try {
      const inv = await fetchInventory(id, c.signal)
      inventory.value = inv
      state.value = 'ready'
      // B9 restore: the shared chips that this machine has; the rest is ignored.
      if (pendingChips) {
        const known = new Set(categories.value.map((x) => x.key as string))
        chips.value = pendingChips.filter((k) => known.has(k)) as Category[]
      }
    } catch {
      if (!c.signal.aborted) state.value = 'error'
    }
    if (!c.signal.aborted) pendingChips = null
    schedule()
  },
  { immediate: true },
)

// B4 (§5.13): while a machine is open and the tab is visible, its stock is reloaded every 60 s in
// place: no skeleton, filter, chips and scroll position stay, rows keep their keys (no re-fade).
// A hidden tab stops the timer; coming back reloads at once and restarts it. A failed reload keeps
// the list on screen (its Stand line says how old it is); after a load error it retries silently.
function schedule() {
  clearInterval(refreshTimer)
  if (import.meta.client && machineId.value != null && document.visibilityState === 'visible')
    refreshTimer = setInterval(refresh, REFRESH_MS)
}
async function refresh() {
  const id = machineId.value
  if (id == null || state.value === 'loading') return
  controller?.abort()
  const c = (controller = new AbortController())
  try {
    const inv = await fetchInventory(id, c.signal)
    if (machineId.value !== id) return
    inventory.value = inv
    state.value = 'ready'
  } catch {
    /* kept: the last list (or the error text) stays until the next reload */
  }
}
function onVisibility() {
  if (document.visibilityState === 'visible') {
    refresh()
    schedule()
  } else clearInterval(refreshTimer)
}
onMounted(() => document.addEventListener('visibilitychange', onVisibility))

onUnmounted(() => {
  document.removeEventListener('visibilitychange', onVisibility)
  clearInterval(refreshTimer)
  clearInterval(clockTimer)
  controller?.abort()
  clearTimeout(searchTimer)
  clearTimeout(trackTimer)
  searchController?.abort()
})

// Groups in the order the API sorts the items (§5.3: the category nodes' order in the backoffice).
// Within a category, sold-out items last (§4.3). Array#sort is stable, so the API's name order stays.
// The F32 filter and the chips narrow the items (AND); groups left empty vanish. `summary` below
// counts unfiltered.
const groups = computed(() => {
  const q = fold(filter.value)
  const all = inventory.value?.items ?? []
  const items = all.filter(
    (i) =>
      (!q || has(i.name, q)) &&(!chips.value.length || chips.value.includes(i.category)),
  )
  return [...new Set(all.map((i) => i.category))]
    .map((category) => ({
      category,
      label: categoryName(category),
      items: items
        .filter((i) => i.category === category)
        .sort((a, b) => soldOut(a) - soldOut(b)),
    }))
    .filter((g) => g.items.length)
})

// §6 panel.summary (F30: product count only): n = items not SoldOut (F39); singular 1 Produkt.
// The same string feeds the visible line and the status line (one atomic contextual message,
// ui-ux-pro-max "Contextual Live Badge Updates").
const summary = computed(() => {
  const products = (inventory.value?.items ?? []).filter((i) => !soldOut(i)).length
  return products === 1 ? S['panel.summaryOne'] : fill(S['panel.summary'], { n: products })
})

// §6 panel.stale (B13/F48): the server sends every item as Unknown once the list is older than
// VENDON_STALE_MINUTES. Names, prices and the filter stay; the rows lose their traffic light.
// Items whose category hides availability (null, §5.3) carry no light either way and are skipped.
const stale = computed(() => {
  const lit = (inventory.value?.items ?? []).filter((i) => i.availability !== null)
  return !!lit.length && lit.every((i) => i.availability === 'Unknown')
})

// §6 panel.updatedAt (§5.13 B4): HH:mm in Europe/Berlin, whatever the visitor's own zone.
const STAND = new Intl.DateTimeFormat('de-DE', { timeZone: 'Europe/Berlin', hour: '2-digit', minute: '2-digit' })
const updatedAt = computed(() =>
  inventory.value?.updatedAt ? STAND.format(new Date(inventory.value.updatedAt)) : null,
)

// B9 (§5.13): the open location, machine and chips mirrored into the query with router.replace
// (no history entry per click; router.options.ts keeps the scroll position for query-only
// changes). Not immediate: pages/index.vue restores the location from the URL first. While the
// shared chips wait for their inventory, the URL keeps them.
watch(
  [() => props.location?.slug, machineId, chips],
  ([slug, id, picked]) => {
    const category = slug ? (pendingChips ?? picked).join(',') : ''
    const query = {
      ...route.query,
      location: slug || undefined,
      machine: slug && id != null ? String(id) : undefined,
      category: category || undefined,
    }
    const same = (['location', 'machine', 'category'] as const).every(
      (k) => (route.query[k] ?? undefined) === query[k],
    )
    if (!same) router.replace({ query, hash: route.hash })
  },
)

// B10 (§5.13, §6 panel.searchAll): the filter's no-results action. Closes the detail and runs the
// list's product search (F31) with the filter text; focus lands in that search field.
const searchAllText = computed(() => filter.value.trim())
function searchAll() {
  query.value = searchAllText.value
  focusSearchNext = true
  emit('select', null)
}

// Search (docs/PLAN.md §4.3 F10): postal-code prefix, or substring of display name, city or street;
// case- and accent-insensitive, so "schluchtern" finds Schlüchtern. Filters the list only, never
// the map. The query lives here, so it survives the detail view and "Alle Automaten".
const query = ref('')
const placeMatch = (l: Location, q: string) =>
  fold(l.postalCode).startsWith(q) ||
  [placeName(l), l.city, l.street].some((field) => has(field, q))

// Product search (§4.3 F31): from 2 folded characters on, `GET /api/search?q=` debounced 250 ms,
// the previous request aborted (ui-ux-pro-max "Autocomplete": results while typing, one request
// per pause). A failed or aborted request is ignored — the place matches still show, no error
// text; the last hits stay until the next response, so the list does not flash while typing.
let searchTimer: ReturnType<typeof setTimeout> | undefined
let searchController: AbortController | null = null
watch(query, (q) => {
  clearTimeout(searchTimer)
  searchController?.abort()
  if (fold(q).length < 2) {
    hits.value = []
    return
  }
  searchTimer = setTimeout(async () => {
    const c = (searchController = new AbortController())
    try {
      hits.value = await fetchSearch(q.trim(), c.signal)
    } catch {
      /* ignored: place matches still show */
    }
  }, 250)
})

// F44: GA4 `search` event once the query has rested for 1 s with ≥ 2 characters — the number of
// list rows only, never the query. A no-op without consent.
let trackTimer: ReturnType<typeof setTimeout> | undefined
watch(query, (q) => {
  clearTimeout(trackTimer)
  if (fold(q).length >= 2)
    trackTimer = setTimeout(() => track('search', { result_count: filtered.value.length }), 1000)
})

// Union of place matches and locations with a machine in the hits, in the usual order. With a
// known position the list is sorted by distance (nearest first), otherwise API order (name).
// §5.2: locations with an in-stock product hit come first (stable, so the order above holds
// within each rank).
const filtered = computed(() => {
  const q = fold(query.value)
  const matches = q
    ? props.locations.filter(
        (l) => placeMatch(l, q) || l.machines.some((m) => hitMachines.value.has(m.id)),
      )
    : props.locations
  const d = props.distances
  const sorted = d ? [...matches].sort((a, b) => (d.get(a.id) ?? 0) - (d.get(b.id) ?? 0)) : matches
  if (!hits.value.length) return sorted
  const rank = (l: Location) => Number(!l.machines.some((m) => hasInStockHit(m.id)))
  return [...sorted].sort((a, b) => rank(a) - rank(b))
})

// The matched products of a row that is in the list only because of a product hit (§4.3 F31,
// §6 R2: dot + word + price): over the location's machines, one entry per name, best availability
// first (§5.2 order: Available, Low, Unknown, SoldOut, then name). [] for place matches.
const AVAILABILITY_ORDER: Record<Availability, number> = { Available: 0, Low: 1, Unknown: 2, SoldOut: 3 }
const productHits = (l: Location): SearchProduct[] => {
  const q = fold(query.value)
  if (!q || placeMatch(l, q)) return []
  const all = l.machines
    .flatMap((m) => hitMachines.value.get(m.id) ?? [])
    .filter((p) => typeof p === 'object') // an R1 backend still sends bare names: ignored, no crash
    .sort(
      (a, b) =>
        (AVAILABILITY_ORDER[a.availability ?? 'Unknown'] ?? 9) -
          (AVAILABILITY_ORDER[b.availability ?? 'Unknown'] ?? 9) ||
        a.name.localeCompare(b.name, 'de'),
    )
  const seen = new Set<string>()
  return all.filter((p) => !seen.has(p.name) && !!seen.add(p.name))
}

// §6 geo.distance: one decimal, de-DE ("3,2 km"), straight line.
const distance = (id: number) => {
  const km = props.distances?.get(id)
  return km == null
    ? null
    : fill(S['geo.distance'], {
        km: km.toLocaleString('de-DE', { minimumFractionDigits: 1, maximumFractionDigits: 1 }),
      })
}

// §6 search.count (list rows = locations) while a query is set. Shown under the search field only
// with ≥ 1 match (0 shows search.noResults instead); the status line announces it either way.
const count = computed(() => {
  if (!fold(query.value)) return ''
  const n = filtered.value.length
  return n === 1 ? S['search.countOne'] : fill(S['search.count'], { n })
})
// §6 geo.locating / geo.unavailable (F24) / geo.blocked (F27): nothing when idle or once a
// position is known.
const GEO_LINE = {
  idle: '',
  ok: '',
  locating: S['geo.locating'],
  failed: S['geo.unavailable'],
  denied: S['geo.blocked'],
} as const
const geoLine = computed(() => GEO_LINE[props.geoState])

// §6 geo.retry (F27) after geo.unavailable / geo.blocked. It stays mounted through any new attempt
// that follows (its own, or HomeView's after a re-allow), so keyboard focus survives the
// locating → failed/denied round trip (a denied site fails within milliseconds) and is still on it
// when a success replaces the list (see the location watcher below). Its own success opens the
// nearest location and focus moves to its heading, as for a pick from the list.
let retrying = false
const reattempt = ref(false) // 'locating' right after 'failed' / 'denied'
const showRetry = computed(
  () =>
    props.geoState === 'failed' ||
    props.geoState === 'denied' ||
    (reattempt.value && props.geoState === 'locating'),
)
watch(
  () => props.geoState,
  (s, old) => {
    reattempt.value = s === 'locating' && (old === 'failed' || old === 'denied')
    if (s === 'locating' || !retrying) return
    retrying = false
    if (s !== 'ok') focusHeadingNext = false
  },
)
function retry() {
  if (props.geoState === 'locating') return
  retrying = true
  focusHeadingNext = true
  emit('locate')
}

// One persistent status line instead of aria-live around the whole list (ui-ux-pro-max
// "Contextual Live Updates": one atomic message, not a competing live region).
const announcement = computed(() => {
  if (!props.location) return [count.value, geoLine.value].filter(Boolean).join(' · ')
  if (state.value === 'error') return S['panel.error']
  if (state.value !== 'ready' || !inventory.value) return ''
  if (!inventory.value.items.length) return S['panel.noStock']
  return [placeName(props.location), summary.value, stale.value && S['panel.stale']]
    .filter(Boolean)
    .join(' · ')
})

const address = (l: Location) =>
  [l.street, `${l.postalCode} ${l.city}`].filter(Boolean).join(', ')

// Focus management: the list button vanishes when the detail replaces it, so a selection made in
// the panel moves focus to the detail heading, and "Alle Automaten" returns it to the button of
// the location just left. AnimatePresence (mode="wait") mounts the new view only after the old one
// has faded out, so focus is triggered from the element refs (a nextTick after the emit would run
// while the old view is still leaving). Vue calls a function ref while the new subtree is still
// detached from the document, hence the nextTick inside it. Map selections set neither flag and
// leave focus on the marker.
let focusHeadingNext = false
let focusButtonId: number | null = null
let focusSearchNext = false // the location left is hidden by the query (it was picked on the map)

function choose(id: number) {
  focusHeadingNext = true
  emit('select', id)
}

function back() {
  const id = props.location?.id
  if (filtered.value.some((l) => l.id === id)) focusButtonId = id ?? null
  else focusSearchNext = true
  emit('select', null)
}

// A selection made without the panel (pages/index.vue locating by itself after the visitor re-allowed
// the location, F27) replaces the list under the focus: if focus was inside the list view (e.g. on
// the retry button), it moves to the detail heading like a list pick. Focus elsewhere (a map pin,
// the section) stays. Pre-flush watcher: the list is still in the DOM here.
const panel = ref<HTMLElement | null>(null)
watch(
  () => props.location,
  (now, before) => {
    if (now && !before && panel.value?.contains(document.activeElement)) focusHeadingNext = true
  },
)

function headingRef(el: unknown) {
  if (!focusHeadingNext || !(el instanceof HTMLElement)) return
  focusHeadingNext = false
  nextTick(() => el.focus({ preventScroll: true }))
}

function searchRef(el: unknown) {
  if (!focusSearchNext || !(el instanceof HTMLElement)) return
  focusSearchNext = false
  nextTick(() => el.focus({ preventScroll: true }))
}

function buttonRef(el: unknown, id: number) {
  if (focusButtonId !== id || !(el instanceof HTMLElement)) return
  focusButtonId = null
  nextTick(() => el.focus({ preventScroll: true }))
}

// §6 stock.* traffic light (B12/F39), mapped 1:1 from `availability`; the server decides, the
// browser never sees a count. Dot plus word, never colour alone (ui-ux-pro-max "Color Only").
// Words on --background #12182a (the panel since F38): success 10.1:1, warning 10.6:1,
// destructive-foreground 6.6:1. Unknown (B13) has no badge: the row shows none, the panel one
// muted panel.stale line instead.
const STOCK: Record<Exclude<Availability, 'Unknown'>, { label: string; text: string; dot: string }> = {
  Available: { label: S['stock.available'], text: 'text-success', dot: 'bg-success' },
  Low: { label: S['stock.low'], text: 'text-warning', dot: 'bg-warning' },
  SoldOut: { label: S['stock.soldOut'], text: 'text-destructive-foreground', dot: 'bg-destructive' },
}
// Badge for an availability, null for Unknown (no light, B13), null (the category hides it, §5.3:
// no dot, no word) or anything unexpected.
const stockOf = (a: Availability | null) => (a == null || a === 'Unknown' ? null : (STOCK[a] ?? null))

// de-DE currency; the callers render nothing for null (§5.3: no price from Vendon, or hidden).
const price = (cents: number) =>
  (cents / 100).toLocaleString('de-DE', { style: 'currency', currency: 'EUR' })

// Category chip (B9, R-F2), ≥ 44 px, the site's Pink focus ring (base :focus-visible). Small text,
// so no Pink fill (§4.3 CI contrast rule): pressed = Pink border + faint Pink wash + check mark
// (ui-ux-pro-max "Color Only": shape, not hue alone); Off White text on both, ≥ 12:1.
// Unpressed border Off White at 40 % (3.4:1 on the page background).
const chip = (pressed: boolean) => [
  'inline-flex min-h-11 cursor-pointer items-center gap-1.5 rounded-full border-2 px-4 text-sm font-bold text-foreground transition-colors duration-200',
  pressed ? 'border-primary bg-primary/15' : 'border-foreground/40 hover:border-foreground/70',
]
const CHECK = {
  class: '-ml-1 size-4 shrink-0',
  viewBox: '0 0 24 24',
  fill: 'none',
  stroke: 'currentColor',
  'stroke-width': 2.5,
  'stroke-linecap': 'round',
  'stroke-linejoin': 'round',
} as const

// §6 geo.nearest badge. Small text, so not on a Pink fill (§4.3 CI contrast rule): Off White on a
// faint Pink wash with a Pink border; the outlined machine-count pill next to it has no wash.
const badge =
  'inline-flex shrink-0 items-center rounded-full border border-primary bg-primary/15 px-2 py-0.5 text-xs font-bold text-foreground'
const muted = 'inline-flex shrink-0 items-center rounded-full border border-border px-2 py-0.5 text-xs font-medium text-muted-foreground'
// F16/F17: md:pr-3 keeps prices ~12 px off the desktop scrollbar (phones have overlay scrollbars
// and keep symmetric sides); a stable gutter stops the content jumping when the list starts or
// stops overflowing (ui-ux-pro-max "Content Jumping"). No top padding here: the stock list starts
// with its sticky heading flush at the edge (F17/F18); the location list adds its own pt-2.
const scrollBox =
  'mt-3 min-h-0 flex-1 overflow-y-auto overscroll-contain border-t border-border/60 md:pr-3 [scrollbar-gutter:stable]'
// R-F2: the detail view scrolls as one below the name. With note, access line, site photo, picker,
// chips and filter above the stock, a list-only scroll box was squeezed to ~0 px in the ~680 px
// desktop panel. -mx-3 px-3: room inside the clip for focus rings, the picker's selection ring
// and check badge (overflow-x would otherwise scroll or cut them); also the F16 gap before the
// scrollbar. No top padding, so the sticky group headings stick flush (F17). On phones the panel
// has no fixed height, so this box simply grows with the page. `relative`: the picker's visually
// hidden radios (absolute) must scroll with their tiles, or keyboard focus jumps the box.
const detailBox =
  'relative -mx-3 min-h-0 flex-1 overflow-x-hidden overflow-y-auto overscroll-contain px-3 pb-1 [scrollbar-gutter:stable]'
</script>

<template>
  <!-- F38 (§4.3 item 7): an outlined box, 2 px Off White, 45 px radius, the page background
       inside (no card fill), so every contrast below is measured on --background #12182a. -->
  <div
    ref="panel"
    class="relative flex h-full flex-col overflow-hidden rounded-card border-2 border-foreground bg-background px-4 pt-6 pb-7 text-foreground min-[375px]:px-6 md:px-7"
  >
    <p role="status" class="sr-only">{{ announcement }}</p>
    <!-- List ↔ detail and location ↔ location cross-fade: arrive decelerating, leave accelerating
         (ui-ux-pro-max). Machine ↔ machine at one location cross-fades only the stock below. -->
    <!-- :initial="false": the server-rendered list shows as is, no fade-in at hydration (R-F1). -->
    <AnimatePresence mode="wait" :initial="false">
      <motion.div
        :key="location?.id ?? 'list'"
        :initial="reduceMotion ? false : { opacity: 0 }"
        :animate="{ opacity: 1, transition: { duration: reduceMotion ? 0 : 0.2, ease: 'easeOut' } }"
        :exit="{ opacity: 0, transition: { duration: reduceMotion ? 0 : 0.15, ease: 'easeIn' } }"
        class="flex min-h-0 flex-1 flex-col"
      >
        <template v-if="location">
          <button
            id="panel-back"
            type="button"
            class="-mt-2 -ml-2 inline-flex min-h-11 w-fit cursor-pointer items-center gap-1 rounded-full px-3 text-sm font-extrabold text-muted-foreground transition-colors duration-200 hover:bg-muted hover:text-foreground"
            @click="back"
          >
            <svg
              class="size-4 shrink-0"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.5"
              stroke-linecap="round"
              stroke-linejoin="round"
              aria-hidden="true"
            >
              <path d="m15 18-6-6 6-6" />
            </svg>
            {{ S['panel.back'] }}
          </button>
          <div class="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1">
            <h3 id="panel-location" :ref="headingRef" tabindex="-1" class="heading rounded-md text-3xl">
              {{ placeName(location) }}
            </h3>
            <span v-if="location.id === nearestId" :class="badge">{{ S['geo.nearest'] }}</span>
          </div>
          <!-- R-F2: back button and name stay put; everything below scrolls as one (detailBox). -->
          <div :class="detailBox">
          <!-- §5.17 A3 (R-F16): this location's banner, first in the details. The header strip's
               language at panel size: Off White on Blue (--muted, 10.8:1), bold, the logo-gradient
               rule along its bottom edge; the image decorative (alt=""), its box reserved; the whole
               text is the link when one is set (≥ 44 px, Pink underline as the cue). No motion. -->
          <section
            v-if="locationBanner"
            :aria-label="S['banner.label']"
            class="mt-2 overflow-hidden rounded-2xl bg-muted text-sm font-bold text-foreground"
          >
            <div class="flex min-h-11 items-center gap-3 px-3 py-1.5">
              <img
                v-if="locationBanner.image"
                :src="locationBanner.image.url"
                alt=""
                :width="locationBanner.image.width"
                :height="locationBanner.image.height"
                decoding="async"
                class="h-8 w-auto max-w-16 shrink-0 rounded-md object-contain"
              />
              <a
                v-if="locationBanner.link"
                :href="locationBanner.link.href"
                :target="locationBanner.link.newTab ? '_blank' : undefined"
                :rel="locationBanner.link.newTab ? 'noopener' : undefined"
                class="inline-flex min-h-11 min-w-0 items-center gap-1.5 rounded-md break-words underline decoration-primary decoration-2 underline-offset-4 transition-colors duration-200 hover:decoration-foreground"
              >
                {{ locationBanner.text }}
                <svg
                  class="size-4 shrink-0"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  stroke-width="1.5"
                  stroke-linecap="round"
                  stroke-linejoin="round"
                  aria-hidden="true"
                >
                  <path d="M5 12h14M13 6l6 6-6 6" />
                </svg>
              </a>
              <p v-else class="min-w-0 py-2 break-words">{{ locationBanner.text }}</p>
            </div>
            <div
              aria-hidden="true"
              class="h-0.5 bg-[linear-gradient(90deg,var(--logo-blue),var(--logo-purple),var(--logo-pink),var(--logo-yellow))]"
            />
          </section>
          <div class="mt-1 flex flex-wrap items-center justify-between gap-x-4">
            <address class="py-1 text-sm not-italic text-muted-foreground">
              {{ address(location) }}
            </address>
            <a
              v-if="location.googleMapsUrl"
              :href="location.googleMapsUrl"
              target="_blank"
              rel="noopener"
              aria-describedby="panel-location"
              class="-mr-2 inline-flex min-h-11 items-center gap-1.5 rounded-full px-2 font-extrabold text-secondary transition-colors duration-200 hover:text-foreground"
            >
              {{ S['panel.route'] }}
              <svg
                class="size-4"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="1.5"
                stroke-linecap="round"
                stroke-linejoin="round"
                aria-hidden="true"
              >
                <path d="M7 17 17 7M8 7h9v9" />
              </svg>
            </a>
          </div>
          <!-- §6 access.* (ST8): a fine-line Pink clock (CI icon rule; decorative, the words carry
               it) and Off White text (15:1); "Zugang" visually hidden, so a screen reader hears what
               the line is. Absent when the editor chose nothing. -->
          <p v-if="access" class="flex items-start gap-2 py-0.5 text-sm">
            <svg
              class="mt-px size-4 shrink-0 text-primary"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.5"
              stroke-linecap="round"
              stroke-linejoin="round"
              aria-hidden="true"
            >
              <circle cx="12" cy="12" r="9" />
              <path d="M12 7v5l3 2" />
            </svg>
            <span class="min-w-0 break-words"><span class="sr-only">{{ S['access.label'] }}: </span>{{ access }}</span>
          </p>
          <!-- §5.15 opening hours (R-F15): a two-column table (days | times), short enough for
               375 px without scrolling; tabular figures keep the times aligned. The open-now badge is
               word + dot like the stock badges (never colour alone; success 10.1:1,
               destructive-foreground 6.6:1 on the background) and appears only after mount. -->
          <div v-if="hours" class="mt-2 text-sm">
            <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
              <h4 id="hours-title" class="font-semibold">{{ S['hours.title'] }}</h4>
              <span
                v-if="openNow != null"
                class="inline-flex items-center gap-1.5 whitespace-nowrap"
                :class="openNow ? 'text-success' : 'text-destructive-foreground'"
              >
                <span class="size-2 rounded-full" :class="openNow ? 'bg-success' : 'bg-destructive'" aria-hidden="true" />
                {{ openNow ? S['hours.openNow'] : S['hours.closedNow'] }}
              </span>
            </div>
            <table class="mt-1 tabular-nums" aria-labelledby="hours-title">
              <tbody>
                <tr v-for="line in hours" :key="line.days">
                  <th scope="row" class="py-0.5 pr-4 text-left align-top font-normal text-muted-foreground">{{ line.days }}</th>
                  <td class="py-0.5">{{ line.times ?? CLOSED_WORD }}</td>
                </tr>
              </tbody>
            </table>
          </div>
          <!-- ST4 note: muted (7.1:1 on the page background), the editor's line breaks kept
               (pre-line), long words wrap instead of widening the panel. -->
          <p v-if="note" class="mt-1 text-sm whitespace-pre-line break-words text-muted-foreground">{{ note }}</p>
          <!-- ST6 site photo, like the F28 machine photo: the box is reserved before it loads
               (full width, 16:9, at most 11 rem tall; object-cover crops), lazy, gone for good after
               an error (ui-ux-pro-max "Content Jumping", "Lazy Loading", descriptive alt). -->
          <img
            v-if="sitePhoto"
            :src="sitePhoto.url"
            :alt="sitePhoto.alt"
            loading="lazy"
            decoding="async"
            width="960"
            height="540"
            class="mt-3 aspect-video max-h-44 w-full shrink-0 rounded-3xl border border-edge bg-muted object-cover"
            @error="sitePhotoFailed = true"
          />

          <!-- Machine picker (§4.3 F15; F41 machine cards), only at 2+ machines: native radios, so
               Tab enters the group at the checked machine and the arrow keys switch (and load)
               machines. One row of tiles (flex, no wrap; each shrinks to fit, 44 px – 4.75 rem): a
               card in the machine's F37 frame colour with its picture (alt="" — the label below is
               the radio's accessible name), or a neutral Blue card (--muted #262e63, Off White label
               inside 10.8:1) for machines without a kiosk colour. Cards keep full colour. Selected =
               3 px Off White ring at a 2 px offset + an Off White check badge with a page-coloured
               rim (ui-ux-pro-max "Color Only": shape, not hue; the rim keeps it apart from the Gelb
               card); hover = 2 px Off White ring at 50 %; the site's Pink focus ring around the
               tile, just outside the selection ring. -->
          <fieldset v-if="location.machines.length > 1" class="mt-2">
            <legend class="text-sm font-bold">{{ S['panel.machinePicker'] }}</legend>
            <!-- Below 375 px (with the panel's px-4 there) five 44 px tiles + 8 px gaps fill the
                 252 px content box exactly at 320 px; the tiles never go below 44 px. -->
            <div class="mt-2.5 flex gap-2 min-[375px]:gap-2.5">
              <label
                v-for="(m, i) in location.machines"
                :key="m.id"
                class="group flex max-w-[4.75rem] min-w-11 flex-1 basis-0 cursor-pointer flex-col items-center gap-1.5 rounded-[0.875rem] text-center text-[0.8125rem] leading-tight font-extrabold break-words text-foreground has-focus-visible:outline-2 has-focus-visible:outline-offset-[5px] has-focus-visible:outline-ring"
              >
                <input v-model="machineId" type="radio" name="machine" :value="m.id" class="sr-only" />
                <span
                  :class="[
                    'relative flex w-full rounded-[0.875rem] ring-offset-2 ring-offset-background transition-shadow duration-200',
                    machineId === m.id
                      ? 'ring-3 ring-foreground'
                      : 'group-hover:ring-2 group-hover:ring-foreground/50',
                    card(m.label)
                      ? 'px-[14.6%] pt-[12.8%] pb-[9.9%]'
                      : 'min-h-11 items-center justify-center bg-muted px-1.5 py-2',
                  ]"
                  :style="card(m.label) ? { background: card(m.label)!.frame } : undefined"
                >
                  <img
                    v-if="card(m.label)"
                    :src="card(m.label)!.src"
                    alt=""
                    width="112"
                    height="186"
                    decoding="async"
                    class="h-auto w-full"
                  />
                  <span v-else class="min-w-0 max-w-full">{{ machineLabel(m.label, i) }}</span>
                  <svg
                    v-if="machineId === m.id"
                    class="absolute -top-2 -right-2 size-5 rounded-full bg-foreground p-0.5 text-background ring-2 ring-background"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="3.5"
                    stroke-linecap="round"
                    stroke-linejoin="round"
                    aria-hidden="true"
                  >
                    <path d="M5 12.5 10 17.5 19 7" />
                  </svg>
                </span>
                <span v-if="card(m.label)" class="min-w-0 max-w-full">{{
                  machineLabel(m.label, i)
                }}</span>
              </label>
            </div>
          </fieldset>

          <!-- Stock of the picked machine; cross-fades when another machine is picked (keyed by
               machine id). No initial fade: the location view around it already fades in. -->
          <AnimatePresence mode="wait" :initial="false">
            <motion.div
              :key="machineId ?? 'none'"
              :initial="reduceMotion ? false : { opacity: 0 }"
              :animate="{ opacity: 1, transition: { duration: reduceMotion ? 0 : 0.2, ease: 'easeOut' } }"
              :exit="{ opacity: 0, transition: { duration: reduceMotion ? 0 : 0.15, ease: 'easeIn' } }"
              class="flex flex-col"
            >
              <!-- Machine photo (F28): the box is reserved from the intrinsic 3:4 ratio (width/height
                   attributes + aspect-ratio), so nothing jumps when it loads; left-aligned like the
                   text column above it; gone for good after an error (ui-ux-pro-max: reserve media
                   space, descriptive alt, lazy load). -->
              <img
                v-if="photo"
                :src="photo.url"
                :alt="photo.alt"
                loading="lazy"
                decoding="async"
                width="1500"
                height="2000"
                class="mt-3 aspect-[3/4] h-48 w-auto shrink-0 self-start rounded-3xl border border-edge bg-muted object-cover"
                @error="photoFailed = true"
              />
              <!-- Category chips (B9, R-F2) above the filter: a labelled group of native toggle
                   buttons (aria-pressed), wrapping instead of clipping (ui-ux-pro-max "Chip
                   Collection Reflow"); 8 px gaps between 44 px targets. While the machine loads, the
                   label and one empty chip-height row hold the place, so the field below does not
                   jump when the chips arrive ("Content Jumping"). -->
              <div
                v-if="state === 'loading' || (state === 'ready' && categories.length)"
                role="group"
                aria-labelledby="panel-chips-label"
                class="mt-3"
              >
                <p id="panel-chips-label" class="text-sm font-bold">{{ S['panel.chips.label'] }}</p>
                <div class="mt-1 flex min-h-11 flex-wrap gap-2">
                  <template v-if="state === 'ready'">
                    <button
                      type="button"
                      :aria-pressed="!chips.length"
                      :class="chip(!chips.length)"
                      @click="chips = []"
                    >
                      <svg v-if="!chips.length" v-bind="CHECK" aria-hidden="true"><path d="M5 12.5 10 17.5 19 7" /></svg>
                      {{ S['panel.chips.all'] }}
                    </button>
                    <button
                      v-for="c in categories"
                      :key="c.key"
                      type="button"
                      :aria-pressed="chips.includes(c.key)"
                      :class="chip(chips.includes(c.key))"
                      @click="toggleChip(c.key)"
                    >
                      <svg v-if="chips.includes(c.key)" v-bind="CHECK" aria-hidden="true"><path d="M5 12.5 10 17.5 19 7" /></svg>
                      {{ c.name || categoryName(c.key) }}
                    </button>
                  </template>
                </div>
              </div>
              <!-- F32 filter field: same look and ≥ 44 px as the list's search field (ui-ux-pro-max
                   "Input Labels": visible label, placeholder only as an example). Always present in
                   the detail view, so the stock below neither jumps nor loses the field while a
                   machine loads. -->
              <label for="panel-search" class="mt-3 block text-sm font-bold">
                {{ S['panel.search.label'] }}
              </label>
              <input
                id="panel-search"
                v-model="filter"
                type="search"
                :placeholder="S['panel.search.placeholder']"
                autocomplete="off"
                enterkeyhint="search"
                class="mt-1 min-h-11 w-full rounded-full border-2 border-primary bg-background px-4 text-base text-foreground placeholder:text-muted-foreground"
              />
              <div
                v-if="state === 'ready' && inventory?.items.length"
                class="mt-3 text-sm text-muted-foreground tabular-nums"
              >
                <p>{{ summary }}</p>
                <p v-if="updatedAt">{{ fill(S['panel.updatedAt'], { datetime: updatedAt }) }}</p>
                <!-- §6 panel.stale (F48): muted like the Stand line it qualifies, not an error
                     colour (the list is still useful); text, not an icon; bold so it is not missed.
                     muted-foreground on the page background 7.1:1. -->
                <p v-if="stale" class="font-bold">{{ S['panel.stale'] }}</p>
              </div>

              <div class="mt-3 border-t border-border/60" :aria-busy="state === 'loading'">
                <p v-if="state === 'error'" class="pt-2 text-destructive-foreground">
                  {{ S['panel.error'] }}
                </p>
                <ul v-else-if="state === 'loading'" class="space-y-2 pt-2" aria-hidden="true">
                  <li v-for="n in 6" :key="n" class="h-12 animate-pulse rounded-2xl bg-muted" />
                </ul>
                <template v-else-if="inventory">
                  <p v-if="!inventory.items.length" class="pt-2 text-muted-foreground">
                    {{ S['panel.noStock'] }}
                  </p>
                  <!-- §6 panel.search.noResults replaces the groups while the filter has no match
                       (ui-ux-pro-max "Empty States": a message, never a blank box). -->
                  <div v-else-if="!groups.length" class="pt-2">
                    <p class="text-muted-foreground">{{ S['panel.search.noResults'] }}</p>
                    <!-- B10 (§5.13): the way out of the dead end (ui-ux-pro-max "No Results": offer
                         the next search, not just a message). From 2 folded characters, the product
                         search's own minimum. Outlined secondary pill like the route link's colour
                         (secondary on the page background 5.0:1), ≥ 44 px, wraps for long text. -->
                    <button
                      v-if="fold(filter).length >= 2"
                      type="button"
                      class="mt-3 inline-flex min-h-11 max-w-full cursor-pointer items-center gap-2 rounded-full border-2 border-secondary px-4 py-2 text-left font-extrabold break-words text-secondary transition-colors duration-200 hover:bg-secondary/10 hover:text-foreground"
                      @click="searchAll"
                    >
                      <svg
                        class="size-4 shrink-0"
                        viewBox="0 0 24 24"
                        fill="none"
                        stroke="currentColor"
                        stroke-width="1.5"
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        aria-hidden="true"
                      >
                        <circle cx="11" cy="11" r="7" />
                        <path d="m20 20-3.5-3.5" />
                      </svg>
                      <span class="min-w-0">{{ fill(S['panel.searchAll'], { q: searchAllText }) }}</span>
                    </button>
                  </div>
                  <section v-for="group in groups" :key="group.category" class="mb-5 last:mb-0">
                    <!-- Sticky inside the detail scroll box, so five groups stay orientable (ui-ux-pro-max).
                         F17: it must hide everything scrolling under it. The box has no top padding
                         (sticky insets are measured from the padding edge), so top-0 sticks flush at
                         the box's top; -mx-3 px-3 bleeds its background over the box's side padding. The
                         hairline stays on unstuck too: a plain group rule, the same line as the rows'
                         dividers, and no browser-specific "stuck" query. -->
                    <h4
                      class="kicker sticky top-0 z-10 -mx-3 mb-1 border-b border-border/60 bg-background px-3 py-1.5 text-xs text-muted-foreground"
                    >
                      {{ group.label }}
                    </h4>
                    <ul class="divide-y divide-border/60">
                      <motion.li
                        v-for="(item, index) in group.items"
                        :key="item.productKey ?? item.name"
                        :initial="reduceMotion ? false : { opacity: 0, y: 8 }"
                        :animate="{ opacity: 1, y: 0 }"
                        :transition="{ duration: 0.25, delay: reduceMotion ? 0 : index * 0.04 }"
                        :class="[
                          'flex items-start gap-3 py-1.5',
                          item.availability === 'SoldOut' && 'text-muted-foreground',
                        ]"
                      >
                        <!-- R3 row: the product thumbnail (B8; 48 px fixed box, lazy, the category
                             pictogram when there is no image — ProductThumb.vue), then the name column
                             and the price. The name column shrinks (min-w-0) and wraps, the price is
                             shrink-0 + nowrap, so a long name never pushes it off its line (ui-ux-pro-max
                             "Compact label layout"). The stock badge (dot + §6 stock.* word, no count
                             since F39) is one unbreakable unit ("Compact Label Overflow"); absent for
                             Unknown (B13) and for null (§5.3: the category hides it). No price for
                             null. Sold out = the whole row muted and sorted last, no strike-through;
                             muted-foreground on the page background 7.1:1.
                             §6 item.selection (B7, R-F2): the slot numbers as a small outlined pill
                             after the name, inside the name column, so it wraps with the name and
                             never pushes the price; inline-block, so it moves to the next line whole
                             and only breaks inside when it is wider than the column. The label is
                             in `title` (pointer) and as visually hidden text (screen readers; an
                             aria-label on a plain span is not reliably read). -->
                        <ProductThumb :src="item.imageUrl ?? null" :alt="item.name" :category="item.category" />
                        <span class="min-w-0 flex-1">
                          <span class="block font-medium leading-snug break-words"
                            >{{ item.name
                            }}<template v-if="selection(item)"
                              >{{ ' ' }}<span
                                :title="S['item.selection.label']"
                                class="ml-0.5 inline-block max-w-full rounded-full border border-foreground/30 px-1.5 align-[0.0625rem] text-xs leading-[1.125rem] font-medium text-muted-foreground tabular-nums"
                                ><span class="sr-only">{{ S['item.selection.label'] }}: </span>{{ selection(item) }}</span
                              ></template
                            ></span
                          >
                          <span
                            v-if="stockOf(item.availability)"
                            :class="[
                              'mt-0.5 flex w-fit items-center gap-1.5 text-sm leading-snug whitespace-nowrap',
                              stockOf(item.availability)!.text,
                            ]"
                          >
                            <span
                              :class="['size-2 shrink-0 rounded-full', stockOf(item.availability)!.dot]"
                              aria-hidden="true"
                            />
                            {{ stockOf(item.availability)!.label }}
                          </span>
                        </span>
                        <span
                          v-if="item.priceCents != null"
                          class="shrink-0 font-bold leading-snug whitespace-nowrap tabular-nums"
                          >{{ price(item.priceCents) }}</span
                        >
                      </motion.li>
                    </ul>
                  </section>
                </template>
              </div>
            </motion.div>
          </AnimatePresence>
          </div>
        </template>

        <template v-else>
          <!-- Same small uppercase label the old panel title had: the section's h2 sits right above,
               so the panel heading stays quiet; in the detail view the location name is the h3.
               §6 panel.title: the fixed total of locations, not the search matches (F26). -->
          <!-- F38: panel.title as the Pink kicker, Extrabold 26 px (large-text rule: Pink 4.1:1 on
               the page background needs ≥ 18.7 px bold). -->
          <h3 class="kicker text-[1.625rem] leading-tight text-primary">
            {{ status === 'ready' ? fill(S['panel.title'], { n: locations.length }) : S['panel.titleLoading'] }}
          </h3>
          <template v-if="status !== 'error'">
            <p class="mt-2 text-muted-foreground">
              {{ S['panel.empty'] }}
            </p>
            <label for="machine-search" class="mt-4 block text-[1.375rem] leading-snug font-bold">
              {{ S['search.label'] }}
            </label>
            <!-- text-base: 16 px keeps iOS from zooming into the field. -->
            <input
              id="machine-search"
              :ref="searchRef"
              v-model="query"
              type="search"
              :placeholder="S['search.placeholder']"
              autocomplete="off"
              enterkeyhint="search"
              class="mt-1 min-h-11 w-full rounded-full border-2 border-primary bg-background px-4 text-base text-foreground placeholder:text-muted-foreground"
            />
            <!-- One small muted block under the field (F24): the visible search.count, then the
                 location feedback, each only when it applies; the list simply starts below it.
                 muted-foreground on the page background 7.1:1. -->
            <p
              v-if="(count && filtered.length) || geoLine"
              class="mt-1.5 text-sm text-muted-foreground tabular-nums"
            >
              <span v-if="count && filtered.length" class="block">{{ count }}</span>
              <!-- The retry button's 44 px hit area comes from min-h-11; -my-3 takes it back out of
                   the 20 px line, so the line stays compact. secondary on the page background 5.0:1. -->
              <span v-if="geoLine" class="block"
                >{{ geoLine }}<template v-if="showRetry"
                  >{{ ' ' }}<button
                    type="button"
                    class="-my-3 inline-flex min-h-11 cursor-pointer items-center rounded-full px-2 font-extrabold text-secondary underline-offset-2 hover:underline"
                    @click="retry"
                  >
                    {{ S['geo.retry'] }}
                  </button></template
                ></span
              >
            </p>
          </template>
          <div :class="[scrollBox, 'pt-2']" :aria-busy="status === 'loading'">
            <!-- The map gets no overlay; its load error is reported here, next to the list. -->
            <p v-if="status === 'error'" role="alert" class="text-destructive-foreground">
              {{ S['map.loadError'] }}
            </p>
            <ul v-else-if="status === 'loading'" class="space-y-1" aria-hidden="true">
              <li v-for="n in 6" :key="n" class="h-14 animate-pulse rounded-2xl bg-muted" />
            </ul>
            <p v-else-if="!filtered.length" class="px-3 py-2 text-muted-foreground">
              {{ S['search.noResults'] }}
            </p>
            <ul v-else class="space-y-1">
              <li v-for="l in filtered" :key="l.id">
                <button
                  :ref="(el) => buttonRef(el, l.id)"
                  type="button"
                  class="flex min-h-11 w-full cursor-pointer items-center gap-3 rounded-2xl px-3 py-2 text-left transition-colors duration-200 hover:bg-muted focus-visible:-outline-offset-2"
                  @click="choose(l.id)"
                >
                  <span class="min-w-0 flex-1">
                    <span class="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                      <span class="text-[1.3125rem] leading-snug font-bold">{{ placeName(l) }}</span>
                      <!-- §6 location.machineCount, only at 2+; outlined, so it reads as a fact and
                           the filled "Am nächsten" badge stays the one that stands out. -->
                      <span v-if="l.machines.length > 1" :class="muted"
                        >{{ fill(S['location.machineCount'], { n: l.machines.length }) }}</span
                      >
                      <span v-if="l.id === nearestId" :class="badge">{{ S['geo.nearest'] }}</span>
                    </span>
                    <span class="block text-base text-muted-foreground">{{ address(l) }}</span>
                    <!-- F31 + §6 R2: the matching products of a row that is here only because of a
                         product hit, one line each: name, then traffic light (dot + stock.* word,
                         never colour alone) and price as one unbreakable unit pushed to the right;
                         when name and unit do not fit one line the unit wraps below the name
                         (flex-wrap), so nothing is truncated or squeezed. Spans only: a button holds
                         phrasing content. Sold out: name muted (7.1:1). -->
                    <span v-if="productHits(l).length" class="mt-1.5 block space-y-1">
                      <span
                        v-for="p in productHits(l)"
                        :key="p.name"
                        class="flex items-center gap-2 text-sm leading-snug"
                      >
                        <!-- R3: the smaller thumbnail (32 px, the same fixed box). Decorative (§6 R3
                             after R-F3: alt="", the row already reads the name). Pictogram from
                             SearchProduct.category (§5.3, R-F4); Other while a backend omits it. -->
                        <ProductThumb small :src="p.imageUrl ?? null" alt="" :category="p.category ?? 'Other'" />
                        <span class="flex min-w-0 flex-1 flex-wrap items-baseline gap-x-2">
                        <span
                          :class="[
                            'min-w-0 break-words',
                            p.availability === 'SoldOut' ? 'text-muted-foreground' : 'font-medium',
                          ]"
                          >{{ p.name }}</span
                        >
                        <span class="ml-auto flex shrink-0 items-center gap-2 whitespace-nowrap tabular-nums">
                          <span
                            v-if="stockOf(p.availability)"
                            :class="['flex items-center gap-1.5', stockOf(p.availability)!.text]"
                          >
                            <span
                              :class="['size-2 shrink-0 rounded-full', stockOf(p.availability)!.dot]"
                              aria-hidden="true"
                            />
                            {{ stockOf(p.availability)!.label }}
                          </span>
                          <span v-if="p.priceCents != null" class="font-bold">{{ price(p.priceCents) }}</span>
                        </span>
                        </span>
                      </span>
                    </span>
                  </span>
                  <span
                    v-if="distance(l.id)"
                    class="shrink-0 text-base whitespace-nowrap text-muted-foreground tabular-nums"
                    >{{ distance(l.id) }}</span
                  >
                  <svg
                    class="size-4 shrink-0 text-muted-foreground"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="1.5"
                    stroke-linecap="round"
                    stroke-linejoin="round"
                    aria-hidden="true"
                  >
                    <path d="m9 18 6-6-6-6" />
                  </svg>
                </button>
              </li>
            </ul>
          </div>
        </template>
      </motion.div>
    </AnimatePresence>
  </div>
</template>
