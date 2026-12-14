<script setup lang="ts">
// The home page (docs/PLAN.md §4.3, was views/HomeView.vue). Editor texts from the `home` node
// (§5.1), locations from §5 `GET /api/locations` — both fetched during SSR, so the hero, the
// section heads and the location list are in the server HTML (Pflichtenheft ST2: the list is the
// text alternative to the map). Map, geolocation and the rotations start in the browser.
import { useReducedMotion } from 'motion-v'
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import { fetchLocations, type Location } from '~/utils/api'
import { useRotation } from '~/utils/rotation'
import { structuredData } from '~/utils/structured'
import { strings as S } from '~/utils/strings'
import type { HomeSection, LocationsSection } from '#shared/types/content'

// Editor texts. Umbraco unreachable → no sections: the page still renders the store finder (header,
// footer, the §6 map.loadError state below); no fallback copy for the other sections (R-F1 "Done when").
const { data: content } = await useContent('home')
const home = computed(() => content.value ?? null)

// §5.6 (R-F6): the sections in editor order, already filtered by the content route (active only,
// first of each type). The store finder always renders: at its block's position, or at the end with
// the §6 texts when there is no homeLocationsSection block.
const LOCATIONS_FALLBACK: LocationsSection = {
  type: 'homeLocationsSection',
  locationsTitle: S['section.locations'],
  locationsKicker: S['section.locations.kicker'],
  locationsLead: S['section.locations.lead'],
}
// §5.17 B12 / L5 + §5.6 (R-F17): the product-wish block renders at its position only while any
// category allows wishes; otherwise it is dropped here, so the rule logic (lastIndex) sees the real
// last section. No block → no wish section. A failed categories read: no section.
const { data: categories } = await useContent('categories')
const wishesOn = computed(() => (categories.value ?? []).some((c) => c.allowWish))
const sections = computed<HomeSection[]>(() => {
  const list = (home.value?.sections ?? []).filter((s) => s.type !== 'homeWishSection' || wishesOn.value)
  return list.some((s) => s.type === 'homeLocationsSection') ? list : [...list, LOCATIONS_FALLBACK]
})
const lastIndex = computed(() => sections.value.length - 1)
const sliderSection = computed(() => sections.value.find((s) => s.type === 'homeSliderSection'))
// §5.6: the hero logo is the page's <h1>; with the hero off or missing a visually hidden <h1> takes
// its place (home metaTitle, else the §6 html title), so there is always exactly one.
const hasHero = computed(() => sections.value.some((s) => s.type === 'homeHeroSection'))

// Head: the `home` node's meta texts; nuxt.config.ts holds the §6 defaults for when it is missing.
useSeoMeta({
  title: () => home.value?.metaTitle || undefined,
  ogTitle: () => home.value?.metaTitle || undefined,
  description: () => home.value?.metaDescription || undefined,
  ogDescription: () => home.value?.metaDescription || undefined,
})

// Line-break rules the alpha hard-coded, applied to the editor's text: a hyphenated word
// (Main-Kinzig-Kreis) never breaks at its hyphens, and "&" stays with the word after it.
const nbsp = (t: string) => t.replace(/ & /g, ' &\u00a0')
const unbroken = (t: string) =>
  nbsp(t)
    .split(/(\S*\w-\w\S*)/)
    .filter(Boolean)
    .map((text) => ({ text, keep: /\w-\w/.test(text) }))
// hero.lead: two lines from md, the break after the first sentence; "Drinks & Mehr" unbroken.
const heroLead = computed(() => {
  const t = (sliderSection.value?.heroLead ?? '').replace(/ & /g, '\u00a0&\u00a0')
  const at = t.search(/[.!?]\s/)
  return at < 0 ? { first: '', rest: t } : { first: t.slice(0, at + 1), rest: t.slice(at + 2) }
})

// Word slider (docs/PLAN.md §4.3 "Website draft" 3, §6 slider.*): one word at a time, wrapping at
// both ends; runs by itself every 4 s (ROTATION_MS) with the slide transition (owner, 2026-12-06), paused on
// hover / keyboard focus, stopped for good by the first arrow click (the WCAG 2.2.2 stop mechanism;
// no pause/play button, owner), never under reduced motion, only on screen (rotation.ts, shared
// with the machine carousel). Words from the slider section's sliderWords.
const SLIDER_WORDS = sliderSection.value?.sliderWords ?? []
// The sections render in a v-for, where a string ref would collect an array; these function refs
// keep each ref a single element (the slider grid, the store finder section, the map card).
const sliderEl = ref<HTMLElement | null>(null)
const setSliderEl = (el: unknown) => (sliderEl.value = el as HTMLElement | null)
const slider = useRotation(SLIDER_WORDS.length, sliderEl)
const { index: wordIndex, step } = slider

// USP icons by position (clock, bag, pin), as in the draft.
const USP_ICONS = ['clock', 'bag', 'pin'] as const

const reduceMotion = useReducedMotion()
// One map marker per location; a location holds one or more machines (docs/PLAN.md §5, B5).
// Fetched during SSR (the list is in the server HTML); a failure renders §6 map.loadError.
const { data: locationData, status: fetchStatus } = await useAsyncData('locations', () => fetchLocations())
const locations = computed<Location[]>(() => locationData.value ?? [])
const status = computed<'loading' | 'ready' | 'error'>(() =>
  fetchStatus.value === 'error' ? 'error' : fetchStatus.value === 'success' ? 'ready' : 'loading',
)
// §5.17 L5 (R-F16): one server-rendered JSON-LD block (structured.ts). Not executed by the browser,
// so the CSP's script-src does not apply to it. Absent while the locations failed to load.
const { data: settings } = await useContent('settings')
const origin = useRequestURL().origin
useHead({
  script: computed(() =>
    locations.value.length
      ? [
          {
            key: 'ld-json',
            type: 'application/ld+json',
            innerHTML: structuredData(
              origin,
              locations.value,
              (categories.value ?? []).filter((c) => c.inMetadata).map((c) => c.name),
              [settings.value?.instagramUrl ?? '', settings.value?.tiktokUrl ?? ''],
            ),
          },
        ]
      : [],
  ),
})
const selectedId = ref<number | null>(null) // location id
const selected = computed(() => locations.value.find((l) => l.id === selectedId.value) ?? null)

// Visitor position (docs/PLAN.md §4.3 "Nearest machine marking"): memory only, never stored or sent.
// Distances and "nearest" are per location.
type Point = Pick<Location, 'lat' | 'lng'>
const position = ref<Point | null>(null)
// Straight-line km, flat-earth (longitude scaled by cos(lat)); plenty within one district.
const KM_PER_DEGREE = 111.195
const km = (a: Point, b: Point) =>
  Math.hypot(a.lat - b.lat, (a.lng - b.lng) * Math.cos((a.lat * Math.PI) / 180)) * KM_PER_DEGREE
const distances = computed(() => {
  const here = position.value
  return here ? new Map(locations.value.map((l) => [l.id, km(here, l)])) : null
})
const nearestId = computed(() => {
  let best: number | null = null
  let bestKm = Infinity
  for (const [id, d] of distances.value ?? []) if (d < bestKm) [best, bestKm] = [id, d]
  return best
})
const mapSection = ref<HTMLElement | null>(null)
const setMapSection = (el: unknown) => (mapSection.value = el as HTMLElement | null)

const route = useRoute()

// §5.17 ST2 / NF1 (R-F16): below md (768 px) a `Karte | Liste` switch shows one of map and list,
// the list first (it is the text alternative). Both stay in the DOM; the one not shown carries
// `hidden` (set in the browser once the width is known; the server HTML hides it by class only, so
// desktop never flashes an empty column). From md up both show and the switch is gone.
const view = ref<'list' | 'map'>('list')
const narrow = ref(false)
let narrowQuery: MediaQueryList | null = null
const onNarrow = () => (narrow.value = narrowQuery?.matches ?? false)
const finderTop = ref<HTMLElement | null>(null)
const setFinderTop = (el: unknown) => (finderTop.value = el as HTMLElement | null)

onMounted(() => {
  narrowQuery = window.matchMedia('(max-width: 767.98px)')
  onNarrow()
  narrowQuery.addEventListener('change', onNarrow)
  // B9 (§5.13): a shared `?location=<slug>` opens that location (InventoryPanel restores machine and
  // chips) and brings the store finder into view; an unknown slug is ignored. In the browser only,
  // so the server HTML stays the list (ST2) and hydration matches.
  const shared = locations.value.find((l) => l.slug === route.query.location)
  if (shared) {
    selectedId.value = shared.id
    nextTick(() => mapSection.value?.scrollIntoView({ block: 'start' }))
  }
  // Never prompt on load: only a permission the visitor granted earlier is used, and then only to
  // mark and sort (no selection, no scrolling). A site blocked earlier shows geo.blocked at once.
  // The same PermissionStatus reports a later re-allow (F27, onPermissionChange).
  navigator.permissions
    ?.query({ name: 'geolocation' })
    .then((p) => {
      if (unmounted) return
      geoPermission = p
      p.addEventListener('change', onPermissionChange)
      if (p.state === 'granted') locate(false)
      else if (p.state === 'denied' && geoState.value === 'idle') geoState.value = 'denied'
    })
    .catch(() => {})
})

onUnmounted(() => {
  unmounted = true
  narrowQuery?.removeEventListener('change', onNarrow)
  geoPermission?.removeEventListener('change', onPermissionChange)
})

function scrollToMap() {
  mapSection.value?.scrollIntoView({
    behavior: reduceMotion.value ? 'auto' : 'smooth',
    block: 'start',
  })
}

// One selection path for marker, panel list and CTA. Below md (§5.17 ST2) the detail lives in the
// list view: a selection from the list keeps it, a marker tap on the map view switches to it (the
// map view has no detail); then the switch scrolls under the sticky header (scroll-mt), so the
// panel's detail header is on screen.
function select(id: number | null) {
  selectedId.value = id
  if (id == null || !narrow.value) return
  view.value = 'list'
  finderTop.value?.scrollIntoView({
    behavior: reduceMotion.value ? 'auto' : 'smooth',
    block: 'start',
  })
}

// Location feedback (F24, docs/PLAN.md §4.3 "UX audit 2" 5 and "Location retry", F27): the panel's
// list view shows geo.locating while the browser is asked, geo.blocked after a permanent denial
// (error code 1: the page cannot prompt again) and geo.unavailable after an error or timeout; the
// last two with the retry button.
const geoState = ref<'idle' | 'locating' | 'ok' | 'failed' | 'denied'>('idle')
let lastFromUser = false // the last attempt came from the CTA or the retry button
let geoPermission: PermissionStatus | null = null
let unmounted = false

function locate(selectNearest: boolean) {
  lastFromUser = selectNearest
  if (!navigator.geolocation) {
    geoState.value = 'failed'
    return
  }
  geoState.value = 'locating'
  navigator.geolocation.getCurrentPosition(
    ({ coords }) => {
      geoState.value = 'ok'
      position.value = { lat: coords.latitude, lng: coords.longitude }
      if (selectNearest && nearestId.value != null) select(nearestId.value)
    },
    (e) => (geoState.value = e.code === e.PERMISSION_DENIED ? 'denied' : 'failed'),
    { timeout: 10000, maximumAge: 600000 },
  )
}

// The visitor re-allowed the site in the browser (site settings) after a failure or denial: locate
// again without being asked, selecting the nearest only if the visitor had asked for it. A grant
// from the prompt itself (state 'locating') is already answered by getCurrentPosition. Browsers
// without the Permissions API rely on the retry button.
function onPermissionChange() {
  if (geoPermission?.state !== 'granted') return
  if (geoState.value === 'failed' || geoState.value === 'denied') locate(lastFromUser)
}

// Bypass for the map's pins (F24, WCAG 2.4.1): lands in the panel's search field, or on
// "Alle Automaten" while a location is shown.
async function skipMap() {
  view.value = 'list'
  await nextTick()
  ;(document.getElementById('machine-search') ?? document.getElementById('panel-back'))?.focus()
}

// Hero CTA. A plain hash jump would scroll to the right place (router.ts / scroll-mt), but it does
// not focus the section; this does, so the next Tab continues in the map, not in the hero.
function focusMap() {
  scrollToMap()
  mapSection.value?.focus({ preventScroll: true })
}

// The hero CTA asks for the location (the prompt comes from this click), then selects the
// nearest location.
function jumpToMap() {
  focusMap()
  if (status.value !== 'error') locate(true)
}
</script>

<template>
  <div>
    <!-- Single element root (no comment above it): the page transition (nuxt.config, out-in) needs one. -->
    <!-- Website draft (docs/PLAN.md §4.3 "Website draft", F36): seeded order hero → word slider →
         USP band → What's inside? → #standorte. No first-screen split any more (the 60/40 rule, the caret, FlipWords, the
         tagline, the social CTAs, the pitch band, the aurora and the glowing dividers are gone);
         sections are separated by plain 1 px Off White lines inside the content width.
         §5.6 (R-F6): the order and which sections show come from the editor's `sections` list. A
         section's closing rule separates it from the next one, so the last section drops its rule
         (the footer bar follows) and keeps a bottom padding instead; the hero never had one. -->
    <h1 v-if="!hasHero" class="sr-only">{{ home?.metaTitle || S['html.title'] }}</h1>
    <!-- Key: the type (each once), the block key for the repeatable free section. -->
    <template v-for="(s, si) in sections" :key="s.type === 'homeTextSection' ? s.id : s.type">
      <!-- Hero (item 2): gradient, hero.kicker over the Hauptlogo, which is the page's <h1>
           (hero.logo.alt). No edge smoke images (owner, 2026-12-06): the only smoke is the animation
           (intro, scroll smoke). -->
      <section v-if="s.type === 'homeHeroSection'" class="hero-backdrop px-6 pt-[clamp(3.5rem,6.7vw,6rem)] pb-[clamp(4rem,8.3vw,7.5rem)] text-center">
        <p class="kicker mx-auto mb-[clamp(1.5rem,2.8vw,2.5rem)] max-w-4xl text-[clamp(1.1875rem,2vw,1.625rem)] leading-snug text-balance text-primary">
          <template v-for="(part, i) in unbroken(s.heroKicker)" :key="i"
            ><span v-if="part.keep" class="whitespace-nowrap">{{ part.text }}</span
            ><template v-else>{{ part.text }}</template></template
          >
        </p>
        <h1>
          <img
            src="/brand/logo-hero.webp"
            :alt="s.heroLogoAlt"
            width="2020"
            height="760"
            fetchpriority="high"
            class="mx-auto h-auto w-[min(47.5rem,100%)]"
          />
        </h1>
      </section>

      <!-- Word slider, hero.lead and the CTA (item 3). -->
      <section
        v-else-if="s.type === 'homeSliderSection'"
        class="mx-auto max-w-[82rem] overflow-x-clip px-4 pt-[clamp(4rem,6.7vw,6rem)] sm:px-6"
        :class="{ 'pb-16': si === lastIndex }"
      >
        <Reveal v-if="SLIDER_WORDS.length" class="relative">
          <!-- Purple specks as in the draft (colour and positions sampled from it, % of this block),
               decorative. -->
          <svg
            aria-hidden="true"
            class="pointer-events-none absolute inset-0 size-full overflow-visible text-speck"
            fill="none"
            stroke="currentColor"
            stroke-width="3"
          >
            <circle cx="45.6%" cy="6%" r="2.5" />
            <circle cx="62.8%" cy="0%" r="2.5" />
            <circle cx="74%" cy="6%" r="7" />
            <circle cx="69.8%" cy="11.6%" r="1" fill="currentColor" />
            <circle cx="81.5%" cy="19.6%" r="2.5" />
            <circle cx="87.2%" cy="17.3%" r="1.5" />
            <circle cx="97.7%" cy="12.2%" r="7" />
            <circle cx="96.5%" cy="17.8%" r="1.5" />
            <circle cx="6.2%" cy="93.8%" r="6" />
            <circle cx="7.4%" cy="99%" r="1.5" />
            <circle cx="16.6%" cy="99%" r="1.5" />
            <circle cx="22.4%" cy="100%" r="2.5" />
            <circle cx="29.8%" cy="87.6%" r="6" />
            <circle cx="41%" cy="81.8%" r="1.5" />
            <circle cx="58.3%" cy="88%" r="1.5" />
          </svg>
          <!-- The sentence for assistive tech; the large type below is its aria-hidden picture. Not a
               live region (§4.3 item 3): nothing is announced every 4 s, the text is the current word. -->
          <p class="sr-only">{{ s.sliderLead }} {{ SLIDER_WORDS[wordIndex] }} {{ s.sliderTail }}</p>
          <!-- 3 × 3 grid: the lead sits on the word's left edge, the tail on its right edge (as in the
               draft), the arrows flank the word row. All three words share one cell, so the slot is
               as wide as the widest word: nothing shifts and the arrows stay put while words change.
               Line spacing (owner, §4.3 item 3): at leading 0.86 each line box is Anton's cap height
               (ascent 1.18, descent 0.33, caps 0.86 em: the half-leading cancels out), so the row gap
               is the visible gap between the glyphs, clamp(12px, 2vw, 28px) + 2 px for the round letters'
               overshoot (S, C: 0.01 em past cap height and baseline); never touching. Hover and
               keyboard focus anywhere in this grid pause the rotation. -->
          <div
            :ref="setSliderEl"
            :style="{ '--slide-dir': slider.dir.value }"
            v-on="slider.listeners"
            class="heading relative mx-auto grid w-max max-w-full grid-cols-[auto_auto_auto] items-center gap-x-[clamp(0.25rem,3vw,3rem)] gap-y-[calc(clamp(0.75rem,2vw,1.75rem)_+_2px)] leading-[0.86]"
          >
            <span aria-hidden="true" class="slider-lead col-start-2 row-start-1 justify-self-start">{{
              s.sliderLead
            }}</span>
            <button
              type="button"
              :aria-label="S['slider.prev']"
              class="slider-arrow col-start-1 row-start-2"
              @click="step(-1)"
            >
              <svg viewBox="0 0 26 30" fill="currentColor" aria-hidden="true">
                <path d="M0 15 26 0v30z" />
              </svg>
            </button>
            <!-- All three words in one cell (as wide as the widest), clipped sideways to it: the slide
                 transition (main.css) moves them by exactly the slot width, nothing else moves. -->
            <span aria-hidden="true" class="slider-word col-start-2 row-start-2 grid overflow-x-clip">
              <span
                v-for="(word, i) in SLIDER_WORDS"
                :key="word"
                :class="slider.slideClass(i)"
                class="col-start-1 row-start-1 text-center"
                >{{ word }}</span
              >
            </span>
            <button
              type="button"
              :aria-label="S['slider.next']"
              class="slider-arrow col-start-3 row-start-2"
              @click="step(1)"
            >
              <svg viewBox="0 0 26 30" fill="currentColor" aria-hidden="true">
                <path d="M26 15 0 0v30z" />
              </svg>
            </button>
            <span aria-hidden="true" class="slider-tail relative col-start-2 row-start-3 justify-self-end"
              >{{ s.sliderTail }}<svg
                viewBox="0 0 70 170"
                fill="none"
                stroke="currentColor"
                stroke-width="2.5"
                stroke-linecap="round"
                stroke-linejoin="round"
                class="absolute top-[-0.3em] left-full ml-[0.35em] h-[1.65em] w-auto"
              >
                <path vector-effect="non-scaling-stroke" d="M8 6c38 4 58 40 36 70-10 14-30 12-30 0 0-14 30-12 36 8 6 22-6 50-30 76" />
                <path vector-effect="non-scaling-stroke" d="M14 150l6 18 18-6" /></svg
            ></span>
          </div>
        </Reveal>

        <Reveal>
          <!-- hero.lead: Pink, Extrabold ≥ 19 px (large-text rule, 4.1:1 on the page); two lines from
               md, the break after the first sentence. -->
          <p
            class="kicker mx-auto mt-8 max-w-[51.25rem] text-center text-[clamp(1.1875rem,1.8vw,1.5rem)] leading-[1.35] tracking-[0.08em] text-balance text-primary normal-case"
          >
            <span v-if="heroLead.first" class="md:block">{{ heroLead.first }}</span>
            {{ heroLead.rest }}
          </p>
          <div class="mt-10 flex justify-center">
            <!-- hero.cta.map: full Pink pill, Off White Extrabold ≥ 22 px (3.6:1, large text), pin
                 icon; jump + focus + location prompt as since F6/F24 (jumpToMap). Below sm the
                 tracking, gap and icon tighten so the label stays on one line at 320 px. -->
            <a
              href="#standorte"
              class="inline-flex min-h-16 w-[min(43.75rem,100%)] items-center justify-center gap-2.5 rounded-full bg-primary px-3 py-3 text-[clamp(1.375rem,2vw,1.75rem)] leading-tight font-extrabold tracking-[0.05em] text-foreground uppercase transition-colors duration-200 hover:bg-primary/85 sm:gap-6 sm:px-6 sm:tracking-[0.08em]"
              @click.exact.prevent="jumpToMap"
            >
              <svg
                class="h-7 w-6 shrink-0 sm:h-[2.125rem] sm:w-[1.875rem]"
                viewBox="0 0 24 28"
                fill="none"
                stroke="currentColor"
                stroke-width="1.5"
                aria-hidden="true"
              >
                <path d="M12 26s9-8.2 9-15a9 9 0 0 0-18 0c0 6.8 9 15 9 15z" />
                <circle cx="12" cy="11" r="3.2" />
              </svg>
              {{ s.heroCta }}
            </a>
          </div>
        </Reveal>
        <hr v-if="si < lastIndex" class="section-rule" />
      </section>

      <!-- USP band (item 4): usp.title, usp.lead, three boxes with a Pink fine-line icon and a label. -->
      <section
        v-else-if="s.type === 'homeUspSection'"
        aria-labelledby="usp-title"
        class="mx-auto max-w-[82rem] px-4 pt-[clamp(4.5rem,7.8vw,7rem)] text-center sm:px-6"
        :class="{ 'pb-16': si === lastIndex }"
      >
        <Reveal>
          <h2 id="usp-title" class="heading text-[clamp(3rem,7vw,6.75rem)] leading-none text-balance">
            {{ s.uspTitle }}
          </h2>
          <p class="kicker mt-6 text-[clamp(1.1875rem,1.8vw,1.625rem)] leading-snug text-balance text-primary">
            {{ s.uspLead }}
          </p>
          <ul class="mt-14 flex flex-wrap gap-x-[clamp(1.5rem,3.75vw,3.375rem)] gap-y-6 sm:gap-y-10">
            <li v-for="(item, i) in s.uspItems" :key="i" class="usp-box">
              <svg v-if="USP_ICONS[i % 3] === 'clock'" class="usp-icon" viewBox="0 0 24 24" aria-hidden="true">
                <circle cx="12" cy="12" r="9.5" />
                <path d="M12 6.5V12l3.5 2" />
              </svg>
              <svg v-else-if="USP_ICONS[i % 3] === 'bag'" class="usp-icon" viewBox="0 0 24 24" aria-hidden="true">
                <path d="M5 8h14l-1 13H6z" />
                <path d="M9 10V6.5a3 3 0 0 1 6 0V10" />
              </svg>
              <svg v-else class="usp-icon" viewBox="0 0 24 28" aria-hidden="true">
                <path d="M12 26s9-8.2 9-15a9 9 0 0 0-18 0c0 6.8 9 15 9 15z" />
                <circle cx="12" cy="11" r="3.2" />
              </svg>
              {{ item }}
            </li>
          </ul>
        </Reveal>
        <hr v-if="si < lastIndex" class="section-rule" />
      </section>

      <!-- What's inside? (item 5, F37): teaser + the five machine types, one carousel. -->
      <MachineTypes
        v-else-if="s.type === 'homeMachinesSection'"
        :title="s.insideTitle"
        :lead="s.insideLead"
        :slides="s.machineSlides"
        :rule="si < lastIndex"
      />

      <!-- The store finder: always in the list (see `sections`). The hero CTA and the header link
           find it by id and ref wherever it sits. -->
      <section
        v-else-if="s.type === 'homeLocationsSection'"
        id="standorte"
        :ref="setMapSection"
        aria-labelledby="standorte-heading"
        tabindex="-1"
        class="mx-auto max-w-6xl scroll-mt-[calc(var(--header-h)_+_1rem)] px-4 py-16 focus:outline-none"
      >
        <!-- Item 7 (F38): section.locations (Anton), the Pink kicker (Extrabold ≥ 19 px, large-text
             rule), the draft's double chevron (decorative), section.locations.lead (Bold, ≈ 640 px
             measure, ui-ux-pro-max "Line Length"); centred like the USP and teaser heads. -->
        <Reveal class="text-center">
          <h2 id="standorte-heading" class="heading text-[clamp(3.5rem,7vw,6.75rem)] leading-none text-balance">
            {{ s.locationsTitle }}
          </h2>
          <p class="kicker mt-6 text-[clamp(1.1875rem,1.8vw,1.625rem)] leading-snug text-balance text-primary">
            {{ s.locationsKicker }}
          </p>
          <svg
            aria-hidden="true"
            class="mx-auto mt-5 text-primary"
            width="44"
            height="30"
            viewBox="0 0 44 30"
            fill="none"
            stroke="currentColor"
            stroke-width="2"
          >
            <path d="M2 2l20 14L42 2" />
            <path d="M2 12l20 14 20-14" />
          </svg>
          <p class="mx-auto mt-5 max-w-[40rem] text-[clamp(1.125rem,1.6vw,1.375rem)] leading-snug font-bold text-pretty">
            {{ s.locationsLead }}
          </p>
        </Reveal>

        <!-- F18: from md up map and panel share one height, the viewport minus the sticky header
             (--header-h, F36) and 1rem air above and below (svh: stable while mobile browser chrome moves, per
             ui-ux-pro-max "Viewport Units"), so the block fits on screen once scrolled to; 30rem
             floor for short windows, 52rem cap for tall ones. Below md the panel grows with the page. -->
        <!-- amount "some" (F24): on a phone this block is ~2.3 screens tall, so a 20 % threshold left
             the map hidden when the section was reached. grid-cols-1 = minmax(0, 1fr): without a
             template the implicit column sized to the panel's min-content and overflowed at 320 px. -->
        <Reveal amount="some" class="mt-8 grid grid-cols-1 gap-6 md:grid-cols-5">
          <!-- §5.17 ST2 / NF1 (R-F16): the Karte | Liste switch below md, two native toggle buttons
               (aria-pressed, both in the tab order) grouped under the section heading. Same language
               as the category chips (ui-ux-pro-max "Touch Target Size" ≥ 44 px, "Touch Spacing" 8 px
               gap, "Focus States" via the base Pink ring): pressed = Pink border + faint Pink wash,
               Off White Bold text on both (≥ 12:1), so the state is not hue alone. -->
          <div
            :ref="setFinderTop"
            role="group"
            aria-labelledby="standorte-heading"
            class="grid scroll-mt-[calc(var(--header-h)_+_1rem)] grid-cols-2 gap-2 rounded-full border-2 border-foreground/40 p-1 md:hidden"
          >
            <button
              v-for="t in (['map', 'list'] as const)"
              :key="t"
              type="button"
              :aria-pressed="view === t"
              :aria-controls="t === 'map' ? 'finder-map' : 'finder-list'"
              :class="[
                'min-h-11 cursor-pointer rounded-full border-2 px-4 text-base font-bold text-foreground transition-colors duration-200',
                view === t ? 'border-primary bg-primary/15' : 'border-transparent hover:border-foreground/40',
              ]"
              @click="view = t"
            >
              {{ t === 'map' ? S['finder.tab.map'] : S['finder.tab.list'] }}
            </button>
          </div>
          <!-- Skip link first in DOM order, visible on focus at the map card's top-right (the zoom
               control owns the top-left); z-10 in this relative box stacks it above the isolated map
               wrapper and its Leaflet panes. Same look as the page's skip link. -->
          <div
            id="finder-map"
            :hidden="narrow && view !== 'map'"
            class="relative md:col-span-3"
            :class="{ 'max-md:hidden': view !== 'map' }"
          >
            <a
              href="#machine-search"
              class="sr-only rounded-full bg-primary text-[1.1875rem] font-extrabold text-primary-foreground focus:not-sr-only focus:absolute focus:top-5 focus:right-5 focus:z-10 focus:px-5 focus:py-2.5"
              @click.prevent="skipMap"
              >{{ S['map.skip'] }}</a
            >
            <div
              class="relative isolate h-80 overflow-hidden rounded-card border border-edge sm:h-96 md:h-[clamp(30rem,calc(100svh_-_var(--header-h)_-_2rem),52rem)]"
            >
              <!-- MachineMap.client.vue: Leaflet only in the browser; this card has its final size
                   from the server render on, so the map mounting into it shifts nothing. -->
              <MachineMap
                :locations="locations"
                :selected-id="selectedId"
                :position="position"
                :nearest-id="nearestId"
                @select="select"
              />
            </div>
          </div>
          <div
            id="finder-list"
            :hidden="narrow && view !== 'list'"
            class="md:col-span-2 md:h-[clamp(30rem,calc(100svh_-_var(--header-h)_-_2rem),52rem)]"
            :class="{ 'max-md:hidden': view !== 'list' }"
          >
            <InventoryPanel
              :locations="locations"
              :status="status"
              :location="selected"
              :distances="distances"
              :nearest-id="nearestId"
              :geo-state="geoState"
              @select="select"
              @locate="locate(true)"
            />
          </div>
        </Reveal>
      </section>
      <!-- Store finder not last (an editor moved it up): the other sections' rule at their width,
           its section's bottom padding as the gap above. -->
      <div
        v-if="s.type === 'homeLocationsSection' && si < lastIndex"
        class="mx-auto max-w-[82rem] px-4 sm:px-6"
      >
        <hr class="section-rule mt-0!" />
      </div>

      <!-- Product wishes (§5.17 B12, R-F17): the block's title and lead; filtered out above while no
           category allows wishes. -->
      <ProductWishes
        v-if="s.type === 'homeWishSection'"
        :title="s.wishTitle"
        :lead="s.wishLead"
        :rule="si < lastIndex"
      />

      <!-- Free sections (§5.6 R-F17 part 2): as many as the editors add, each at its position. -->
      <TextSection v-if="s.type === 'homeTextSection'" :section="s" :rule="si < lastIndex" />
    </template>
  </div>
</template>

<style scoped>
@reference "../assets/main.css";

/* Word slider type (§4.3: the word ≈ 19vw, max ≈ 280 px, never wider than the viewport at 320 px).
   Below sm the word is sized from the width that is left beside the two 44 px arrows instead,
   which is larger than 19vw there and still fits at 320 px; lead and tail keep the draft's ratio
   to it (≈ 0.34 / 0.37). */
.slider-word {
  font-size: calc((100vw - 9rem) / 2.7);
}
@media (min-width: 40rem) {
  .slider-word {
    font-size: min(19vw, 17.5rem);
  }
}
.slider-lead {
  font-size: clamp(2rem, 6vw, 6rem);
}
.slider-tail {
  font-size: clamp(2.25rem, 7vw, 6.5rem);
}
/* slider.prev / slider.next: ≥ 44 px, the draft's filled triangles; Pink on hover (non-text,
   4.1:1 on the page). */
.slider-arrow {
  @apply grid size-11 place-items-center rounded-full text-foreground transition-colors duration-200 hover:text-primary sm:size-12;
}
.slider-arrow svg {
  @apply h-[1.375rem] w-auto sm:h-[1.875rem];
}

/* USP boxes (draft: #142034 = --card, 45 px radius). Pink line icons on the card 3.8:1 (non-text). */
.usp-box {
  @apply flex flex-[1_1_16.25rem] flex-col items-center gap-[1.375rem] rounded-card bg-card px-6 py-9 text-[clamp(1.25rem,1.8vw,1.625rem)] leading-snug font-bold tracking-[0.08em] sm:py-11;
}
.usp-icon {
  @apply size-[3.25rem] fill-none stroke-primary stroke-[1.5];
  stroke-linecap: round;
  stroke-linejoin: round;
}

/* Section rule (draft): a plain 1 px Off White line inside the content width. */
.section-rule {
  @apply mt-[clamp(4.5rem,8.3vw,7.5rem)] border-0 border-t border-foreground;
}
</style>
