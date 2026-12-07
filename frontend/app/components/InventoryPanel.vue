<script setup lang="ts">
import { AnimatePresence, motion, useReducedMotion } from 'motion-v'
import { computed, nextTick, onUnmounted, ref, watch } from 'vue'
import {
  fetchInventory,
  fetchSearch,
  placeName,
  type Availability,
  type Category,
  type Inventory,
  type Location,
  type SearchHit,
} from '~/utils/api'
import { track } from '~/utils/analytics'
import { fill, strings as S } from '~/utils/strings'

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

// §6 labels; key order = §5 display order (age-restricted goods first, `Other` last: products no
// keyword matched, B7).
const CATEGORY_LABEL: Record<Category, string> = {
  Vape: S['category.Vape'],
  Tobacco: S['category.Tobacco'],
  Accessory: S['category.Accessory'],
  Drink: S['category.Drink'],
  Snack: S['category.Snack'],
  Other: S['category.Other'],
}

// 1 for a sold-out item, else 0: sort key (sold out last) and the summary's filter.
const soldOut = (i: { availability: Availability }) => Number(i.availability === 'SoldOut')

// Case- and accent-insensitive key for both searches (place list, F10; detail filter, F32):
// "schluchtern" finds Schlüchtern.
const fold = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim()

const reduceMotion = useReducedMotion()
const state = ref<'idle' | 'loading' | 'error' | 'ready'>('idle')
const inventory = ref<Inventory | null>(null)
let controller: AbortController | null = null

// Product search hits (§4.3 F31): machine id → matching in-stock product names, from the last
// completed `GET /api/search`; empty while the query is shorter than 2 characters. Declared before
// the machine watcher below, which reads it synchronously (immediate).
const hits = ref<SearchHit[]>([])
const hitMachines = computed(() => new Map(hits.value.map((h) => [h.machineId, h.products])))

// The picked machine (§4.3 F15): a new location preselects its first machine (API order, by label);
// with product hits (F31) the first of its machines that has one.
const machineId = ref<number | null>(null)
watch(
  () => props.location?.id,
  () => {
    const machines = props.location?.machines ?? []
    machineId.value = (machines.find((m) => hitMachines.value.has(m.id)) ?? machines[0])?.id ?? null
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
    if (id == null) {
      state.value = 'idle'
      return
    }
    state.value = 'loading'
    const c = (controller = new AbortController())
    try {
      inventory.value = await fetchInventory(id, c.signal)
      state.value = 'ready'
    } catch {
      if (!c.signal.aborted) state.value = 'error'
    }
  },
  { immediate: true },
)

onUnmounted(() => {
  controller?.abort()
  clearTimeout(searchTimer)
  clearTimeout(trackTimer)
  searchController?.abort()
})

// Within a category, sold-out items last (§4.3). Array#sort is stable, so the API's name order stays.
// The F32 filter narrows the items; groups left empty vanish. `summary` below counts unfiltered.
const groups = computed(() => {
  const q = fold(filter.value)
  const items = (inventory.value?.items ?? []).filter((i) => !q || fold(i.name).includes(q))
  return (Object.keys(CATEGORY_LABEL) as Category[])
    .map((category) => ({
      category,
      label: CATEGORY_LABEL[category],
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
const stale = computed(
  () =>
    !!inventory.value?.items.length &&
    inventory.value.items.every((i) => i.availability === 'Unknown'),
)

// §6 panel.updatedAt, no seconds.
const updatedAt = computed(() =>
  inventory.value?.updatedAt
    ? new Date(inventory.value.updatedAt).toLocaleString('de-DE', {
        dateStyle: 'medium',
        timeStyle: 'short',
      })
    : null,
)

// Search (docs/PLAN.md §4.3 F10): postal-code prefix, or substring of display name, city or street;
// case- and accent-insensitive, so "schluchtern" finds Schlüchtern. Filters the list only, never
// the map. The query lives here, so it survives the detail view and "Alle Automaten".
const query = ref('')
const placeMatch = (l: Location, q: string) =>
  fold(l.postalCode).startsWith(q) ||
  [placeName(l), l.city, l.street].some((field) => fold(field).includes(q))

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
const filtered = computed(() => {
  const q = fold(query.value)
  const matches = q
    ? props.locations.filter(
        (l) => placeMatch(l, q) || l.machines.some((m) => hitMachines.value.has(m.id)),
      )
    : props.locations
  const d = props.distances
  return d ? [...matches].sort((a, b) => (d.get(a.id) ?? 0) - (d.get(b.id) ?? 0)) : matches
})

// The names line of a row that is in the list only because of a product hit: all hit names over
// the location's machines, deduplicated, joined with " · " (§4.3 F31). "" for place matches.
const productsLine = (l: Location) => {
  const q = fold(query.value)
  if (!q || placeMatch(l, q)) return ''
  return [...new Set(l.machines.flatMap((m) => hitMachines.value.get(m.id) ?? []))].join(' · ')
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

const price = (cents: number) =>
  (cents / 100).toLocaleString('de-DE', { style: 'currency', currency: 'EUR' })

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
</script>

<template>
  <!-- F38 (§4.3 item 7): an outlined box, 2 px Off White, 45 px radius, the page background
       inside (no card fill), so every contrast below is measured on --background #12182a. -->
  <div
    ref="panel"
    class="relative flex h-full flex-col overflow-hidden rounded-card border-2 border-foreground bg-background px-6 pt-6 pb-7 text-foreground md:px-7"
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
          <div class="flex flex-wrap items-center justify-between gap-x-4">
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
            <div class="mt-2.5 flex gap-2.5">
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
              class="flex min-h-0 flex-1 flex-col"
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

              <div :class="scrollBox" :aria-busy="state === 'loading'">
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
                  <p v-else-if="!groups.length" class="pt-2 text-muted-foreground">
                    {{ S['panel.search.noResults'] }}
                  </p>
                  <section v-for="group in groups" :key="group.category" class="mb-5 last:mb-0">
                    <!-- Sticky inside the panel's scroll box, so five groups stay orientable (ui-ux-pro-max).
                         F17: it must hide everything scrolling under it. The box has no top padding
                         (sticky insets are measured from the padding edge), so top-0 sticks flush at
                         the box's top; md:-mr-3 md:pr-3 bleeds its background over the F16 right gap. The
                         hairline stays on unstuck too: a plain group rule, the same line as the rows'
                         dividers, and no browser-specific "stuck" query. -->
                    <h4
                      class="kicker sticky top-0 z-10 mb-1 border-b border-border/60 bg-background py-1.5 text-xs text-muted-foreground md:-mr-3 md:pr-3"
                    >
                      {{ group.label }}
                    </h4>
                    <ul class="divide-y divide-border/60">
                      <motion.li
                        v-for="(item, index) in group.items"
                        :key="item.productId"
                        :initial="reduceMotion ? false : { opacity: 0, y: 8 }"
                        :animate="{ opacity: 1, y: 0 }"
                        :transition="{ duration: 0.25, delay: reduceMotion ? 0 : index * 0.04 }"
                        :class="[
                          'flex items-start gap-3 py-1.5',
                          item.availability === 'SoldOut' && 'text-muted-foreground',
                        ]"
                      >
                        <!-- Text row (B7/F29, no product images): the name column shrinks (min-w-0) and
                             wraps, the price is shrink-0 + nowrap, so a long name never pushes it off
                             its line (ui-ux-pro-max "Compact label layout"). The stock badge (dot +
                             §6 stock.* word, no count since F39) is one unbreakable unit ("Compact
                             Label Overflow"). Sold out = the whole row muted and sorted last, no
                             strike-through; muted-foreground on the page background 7.1:1. -->
                        <span class="min-w-0 flex-1">
                          <span class="block font-medium leading-snug break-words">{{ item.name }}</span>
                          <span
                            v-if="item.availability !== 'Unknown'"
                            :class="[
                              'mt-0.5 flex w-fit items-center gap-1.5 text-sm leading-snug whitespace-nowrap',
                              STOCK[item.availability].text,
                            ]"
                          >
                            <span
                              :class="['size-2 shrink-0 rounded-full', STOCK[item.availability].dot]"
                              aria-hidden="true"
                            />
                            {{ STOCK[item.availability].label }}
                          </span>
                        </span>
                        <span class="shrink-0 font-bold leading-snug whitespace-nowrap tabular-nums">{{
                          price(item.priceCents)
                        }}</span>
                      </motion.li>
                    </ul>
                  </section>
                </template>
              </div>
            </motion.div>
          </AnimatePresence>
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
                    <!-- F31: the matching products of a row that is here only because of a product
                         hit; one line, ellipsis, the full list in `title` (ui-ux-pro-max "Truncation":
                         ellipsis plus a way to the full text). muted-foreground on the page background 7.1:1.
                         contain-inline-size: the nowrap text must not count towards the panel's
                         min-content width, or the phone grid column grows past the viewport. -->
                    <span
                      v-if="productsLine(l)"
                      class="block truncate text-base text-muted-foreground contain-inline-size"
                      :title="productsLine(l)"
                      >{{ productsLine(l) }}</span
                    >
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
