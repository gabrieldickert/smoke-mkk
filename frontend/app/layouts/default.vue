<script setup lang="ts">
// The alpha's App.vue (docs/PLAN.md §4.3 "Rebuild"): skip link, header, <main>, footer, smoke,
// age gate, consent banner. Instagram, contact address, footer claim, GA id and the age-gate switch
// come from the `settings` node (§5.1); the rest of the copy from utils/strings.ts.
import { onClickOutside } from '@vueuse/core'
import { useReducedMotion } from 'motion-v'
import { onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { type CustomCode, gaId, initAnalytics, openConsent } from '~/utils/analytics'
import { strings as S } from '~/utils/strings'

const route = useRoute()
const reduceMotion = useReducedMotion()

const { data: settings } = await useContent('settings')
// §5.3 A3: the first published banner without a location, if any. A failed read just shows no
// strip. §5.17 (R-F16): banners with a location show only in that location's panel (InventoryPanel).
const { data: banners } = await useContent('banner')
const banner = computed(() => (Array.isArray(banners.value) ? banners.value : []).find((b) => !b.locationSlug) ?? null)
// §5.5 preview (R-F5): true while this visitor carries a valid smk_preview cookie. SSR forwards the
// cookie to the content route, so the badge and its bottom padding are in the first HTML (no shift).
const { data: preview } = await useContent('preview')
const previewActive = computed(() => preview.value?.active === true)
const instagram = computed(() => settings.value?.instagramUrl || null)
// R-F23: undefined until the backend sends the field (R-B36) -> no link.
const tiktok = computed(() => settings.value?.tiktokUrl || null)
// Official TikTok mark (owner 2026-12-14), path verbatim from Simple Icons' tiktok.svg (CC0; mark
// ® TikTok, used unaltered), viewBox 0 0 24 24; shared by the header and footer link.
const TIKTOK_PATH =
  'M12.525.02c1.31-.02 2.61-.01 3.91-.02.08 1.53.63 3.09 1.75 4.17 1.12 1.11 2.7 1.62 4.24 1.79v4.03c-1.44-.05-2.89-.35-4.2-.97-.57-.26-1.1-.59-1.62-.93-.01 2.92.01 5.84-.02 8.75-.08 1.4-.54 2.79-1.35 3.94-1.31 1.92-3.58 3.17-5.91 3.21-1.43.08-2.86-.31-4.08-1.03-2.02-1.19-3.44-3.37-3.65-5.71-.02-.5-.03-1-.01-1.49.18-1.9 1.12-3.72 2.58-4.96 1.66-1.44 3.98-2.13 6.15-1.72.02 1.48-.04 2.96-.04 4.44-.99-.32-2.15-.23-3.02.37-.63.41-1.11 1.04-1.36 1.75-.21.51-.15 1.07-.14 1.61.24 1.64 1.82 3.02 3.5 2.87 1.12-.01 2.19-.66 2.77-1.61.19-.33.4-.67.41-1.06.1-1.79.06-3.57.07-5.36.01-4.03-.01-8.05.02-12.07z'
const email = computed(() => settings.value?.contactEmail || null)
// §5.5: no analytics while previewing — GA counts as unset (no banner, no gtag, track() no-ops).
const GA_ID = computed(() => (previewActive.value ? null : gaId(settings.value?.gaMeasurementId)))
// §5.11 (R-F12): the editor's code, behind the same consent and likewise off while previewing.
// Either GA or custom code makes the banner and the footer's Cookie-Einstellungen appear.
const custom = computed<CustomCode | null>(() =>
  !previewActive.value && settings.value?.customScript
    ? { vars: settings.value.scriptVars ?? {}, script: settings.value.customScript }
    : null,
)
const consentAsked = computed(() => GA_ID.value !== null || custom.value !== null)
// §5.10 (R-F8): the editor's header/footer links (settings, Multi URL Picker), in editor order.
const headerLinks = computed(() => settings.value?.headerLinks ?? [])
const footerLinks = computed(() => settings.value?.footerLinks ?? [])
// Unknown settings (Umbraco unreachable) keep the 18+ question on: the safe default.
const ageGate = computed(() => settings.value?.ageGateEnabled ?? true)

// §6 footer.claim: `{year}` = the current year. The alpha kept "Smoke MKK -" together and the part
// after the dash on one line; same here for the editor's text.
const claim = computed(() => {
  const text = (settings.value?.footerClaim ?? '').replace('{year}', String(new Date().getFullYear()))
  const at = text.indexOf(' - ')
  return at < 0 ? { head: text, tail: '' } : { head: `${text.slice(0, at)} -`, tail: text.slice(at + 3) }
})

// Smoke (docs/PLAN.md §4.3): the intro once per full page load and the scroll smoke, neither under
// reduced motion. SSR renders the intro's cover (CSS hides it under reduced motion and without JS);
// the browser decides in onMounted: unmount under reduced motion, else run until AgeGate reports
// the gate closed. The scroll smoke exists in the browser only.
const smoke = ref(true)
const motionOk = ref(false)
const gateClosed = ref(false)

// F44: GA4 only when configured and consented. While the consent banner shows, the page is padded
// by its height, so the footer links are never covered.
const bannerHeight = ref(0)

onMounted(() => {
  motionOk.value = !window.matchMedia('(prefers-reduced-motion: reduce)').matches
  if (!motionOk.value) smoke.value = false
  initAnalytics(GA_ID.value, custom.value)
})

// §5.10 small-screen menu (native <details>): closes on navigation, on Escape (focus back on its
// button) and on a click outside, which <details> does not do by itself.
const menu = ref<HTMLDetailsElement | null>(null)
const closeMenu = () => {
  if (menu.value) menu.value.open = false
}
watch(() => route.fullPath, closeMenu)
onClickOutside(menu, closeMenu)
function menuKey(e: KeyboardEvent) {
  if (e.key !== 'Escape' || !menu.value?.open) return
  closeMenu()
  menu.value.querySelector('summary')?.focus()
}

const scrollBehavior = (): ScrollBehavior => (reduceMotion.value ? 'auto' : 'smooth')

// Already on /#standorte: the router sees a duplicate navigation and does not scroll again,
// so scroll here (the section's scroll-margin keeps it clear of the header).
function toLocations(e: MouseEvent) {
  if (route.path !== '/' || route.hash !== '#standorte') return
  e.preventDefault()
  document.getElementById('standorte')?.scrollIntoView({ behavior: scrollBehavior(), block: 'start' })
}

// header.home and the wordmark: / at the top. Already on / (no hash) the router ignores the
// duplicate navigation, so scroll up here; from /#… or another page the router does it
// (app/router.options.ts).
function toTop(e: MouseEvent) {
  if (route.fullPath !== '/') return
  e.preventDefault()
  window.scrollTo({ top: 0, behavior: scrollBehavior() })
}
</script>

<template>
  <div class="flex min-h-svh flex-col" :style="bannerHeight ? { paddingBottom: `${bannerHeight}px` } : undefined">
    <a
      href="#main"
      class="sr-only rounded-full bg-primary text-[1.1875rem] font-extrabold text-primary-foreground focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-[1300] focus:px-5 focus:py-2.5"
      >{{ S.skipLink }}</a
    >
    <!-- Header (docs/PLAN.md §4.3 "Website draft" 1, F36): the draft's #0E0F18 bar, 86 px from lg
         (--header-h in main.css), 64 px below. Wordmark left (F35 vector, 362:71); right Instagram,
         Home, Standorte (Anton, Off White) and the Kontakt pill (Pink, dark purple Anton 24 px: the
         large-text rule for 4.4:1). WhatsApp waits for the owner's number (§10). Below sm one row
         cannot hold all five: Instagram (also in the footer) and Home (the wordmark goes to the same
         place) start at sm, and the paddings tighten below 375 px so wordmark + Standorte + Kontakt
         fit at 320 px. Hover: a Pink underline, so the text stays Off White at every size.
         §5.10 (R-F8): the editor's headerLinks (max 3) sit between Standorte and Kontakt in the
         same style, inline from xl; below xl (three editor titles of unknown length do not fit next
         to the wordmark) they go into a native <details> menu button (header.menu) in the same
         place. Below sm the 24 px Kontakt pill leaves no room for Standorte and the menu button
         side by side (measured at 375 px), so while there are editor links Standorte moves into the
         menu as its first entry there. NuxtLink sets aria-current="page" on the current page; the editor links show it as
         a lasting Pink underline. -->
    <header class="sticky top-0 z-[1200] bg-bar">
      <div
        class="mx-auto flex h-16 max-w-[90rem] items-center justify-between gap-2 px-2 min-[375px]:px-4 lg:h-[5.375rem] lg:px-[clamp(1rem,4vw,3.5rem)]"
      >
        <NuxtLink to="/" class="inline-flex min-h-11 shrink-0 items-center rounded-lg" @click="toTop">
          <img
            src="/brand/logo-vereinfacht.svg"
            :alt="S['header.logo.alt']"
            width="362"
            height="71"
            class="h-5 w-auto min-[375px]:h-6 sm:h-8 lg:h-12"
          />
        </NuxtLink>
        <nav class="flex items-center gap-0.5 min-[375px]:gap-1 sm:gap-2 lg:gap-7">
          <a
            v-if="instagram"
            :href="instagram"
            target="_blank"
            rel="noopener"
            :aria-label="S['header.instagram']"
            class="hidden size-11 place-items-center rounded-full text-foreground transition-colors duration-200 hover:text-secondary sm:grid"
          >
            <svg
              class="size-6"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.5"
              stroke-linecap="round"
              aria-hidden="true"
            >
              <rect x="3.5" y="3.5" width="17" height="17" rx="5" />
              <circle cx="12" cy="12" r="4" />
              <circle cx="17.2" cy="6.8" r="0.6" fill="currentColor" />
            </svg>
          </a>
          <a
            v-if="tiktok"
            :href="tiktok"
            target="_blank"
            rel="noopener"
            :aria-label="S['header.tiktok']"
            class="hidden size-11 place-items-center rounded-full text-foreground transition-colors duration-200 hover:text-secondary sm:grid"
          >
            <svg class="size-5" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
              <path :d="TIKTOK_PATH" />
            </svg>
          </a>
          <NuxtLink to="/" class="nav-link hidden sm:inline-flex" @click="toTop">{{ S['header.home'] }}</NuxtLink>
          <NuxtLink
            :to="{ path: '/', hash: '#standorte' }"
            class="nav-link"
            :class="headerLinks.length ? 'hidden sm:inline-flex' : 'inline-flex'"
            @click="toLocations"
            >{{ S['header.locations'] }}</NuxtLink
          >
          <NuxtLink
            v-for="(l, i) in headerLinks"
            :key="`h-${i}`"
            :to="l.href"
            :target="l.newTab ? '_blank' : undefined"
            :rel="l.newTab ? 'noopener noreferrer' : undefined"
            class="nav-link nav-editor hidden xl:inline-flex"
            >{{ l.title }}</NuxtLink
          >
          <details v-if="headerLinks.length" ref="menu" class="group relative xl:hidden" @keydown="menuKey">
            <summary
              :aria-label="S['header.menu']"
              class="grid size-11 cursor-pointer list-none place-items-center rounded-full text-foreground transition-colors duration-200 hover:text-secondary group-open:bg-muted [&::-webkit-details-marker]:hidden"
            >
              <svg
                class="size-6"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="1.5"
                stroke-linecap="round"
                aria-hidden="true"
              >
                <path class="group-open:hidden" d="M4 7h16M4 12h16M4 17h16" />
                <path class="hidden group-open:block" d="M6 6l12 12M18 6L6 18" />
              </svg>
            </summary>
            <ul
              class="absolute top-[calc(100%+0.625rem)] right-0 z-10 flex w-max max-w-[calc(100vw-1rem)] min-w-48 flex-col gap-1 rounded-2xl border border-edge bg-bar p-2 shadow-lg shadow-black/40 lg:top-[calc(100%+1.2rem)]"
            >
              <li class="sm:hidden">
                <NuxtLink
                  :to="{ path: '/', hash: '#standorte' }"
                  class="nav-link flex w-full rounded-xl px-3"
                  @click="toLocations"
                  >{{ S['header.locations'] }}</NuxtLink
                >
              </li>
              <li v-for="(l, i) in headerLinks" :key="`m-${i}`">
                <NuxtLink
                  :to="l.href"
                  :target="l.newTab ? '_blank' : undefined"
                  :rel="l.newTab ? 'noopener noreferrer' : undefined"
                  class="nav-link nav-editor flex w-full rounded-xl px-3 break-words"
                  >{{ l.title }}</NuxtLink
                >
              </li>
            </ul>
          </details>
          <!-- §6 R4: header.contact → the contact form page (was the footer #kontakt). -->
          <NuxtLink
            to="/kontakt"
            class="heading inline-flex h-11 items-center rounded-full bg-primary px-3 text-2xl leading-none tracking-[0.04em] text-primary-foreground transition duration-200 hover:brightness-110 min-[375px]:px-4 lg:px-12"
            >{{ S['header.contact'] }}</NuxtLink
          >
        </nav>
      </div>
    </header>

    <!-- A3 banner (§5.3, R-F3): one strip under the header on every page while a banner is
         published; not rendered at all otherwise, so no gap. Scrolls with the page (the header stays
         the only sticky bar). Off White on Blue (--muted #262e63) 10.8:1, bold; a 2 px logo-gradient
         rule underneath marks it as the brand's own note. The whole text is the link when one is set
         (≥ 44 px target, Pink underline as the cue, Off White on hover). The image is decorative
         (alt="": the text carries the message), 32 px tall, its box reserved from the media's pixel
         size. No animation at all, so nothing to switch off under reduced motion. -->
    <section v-if="banner?.text" :aria-label="S['banner.label']" class="bg-muted text-foreground">
      <div
        class="mx-auto flex min-h-11 max-w-[90rem] items-center justify-center gap-3 px-4 py-1.5 text-center text-sm font-bold sm:text-base"
      >
        <img
          v-if="banner.image"
          :src="banner.image.url"
          alt=""
          :width="banner.image.width"
          :height="banner.image.height"
          decoding="async"
          class="h-8 w-auto max-w-16 shrink-0 rounded-md object-contain"
        />
        <a
          v-if="banner.link"
          :href="banner.link.href"
          :target="banner.link.newTab ? '_blank' : undefined"
          :rel="banner.link.newTab ? 'noopener' : undefined"
          class="inline-flex min-h-11 min-w-0 items-center gap-1.5 rounded-md break-words text-balance underline decoration-primary decoration-2 underline-offset-4 transition-colors duration-200 hover:decoration-foreground"
        >
          {{ banner.text }}
          <svg
            class="size-4 shrink-0"
            width="16"
            height="16"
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
        <p v-else class="min-w-0 py-2 break-words text-balance">{{ banner.text }}</p>
      </div>
      <div
        aria-hidden="true"
        class="h-0.5 bg-[linear-gradient(90deg,var(--logo-blue),var(--logo-purple),var(--logo-pink),var(--logo-yellow))]"
      />
    </section>

    <main id="main" tabindex="-1" class="flex-1 focus:outline-none">
      <slot />
    </main>

    <!-- Footer (docs/PLAN.md §4.3 "Website draft" 8, F36): #kontakt, the #0E0F18 bar. Centre:
         footer.email (mailto), footer.claim, then Instagram · Datenschutz · Impressum (F47) and the
         editor's footerLinks (§5.10). Left and right the decorative Modak words (aria-hidden, one word
         group per line, from lg: below that they would squeeze the centre). From lg the centre may
         shrink (flex-initial), so the longer link row wraps instead of pushing the words off the
         page. The #kontakt anchor stays (§6 R4); header.contact now opens /kontakt. -->
    <footer
      id="kontakt"
      class="scroll-mt-[var(--header-h)] bg-bar px-6 py-16 lg:px-[clamp(1.5rem,5vw,4.75rem)] lg:py-24"
      :class="{ 'pb-32 sm:pb-24': previewActive }"
    >
      <div class="mx-auto flex max-w-[90rem] items-center justify-between gap-10">
        <p aria-hidden="true" class="footer-decor hidden lg:block">
          <template v-for="(group, i) in decorLines(S['footer.decor.left'])" :key="i"
            ><br v-if="i" />{{ group }}</template
          >
        </p>
        <div class="flex min-w-0 flex-1 flex-col items-center gap-4 text-center lg:flex-initial">
          <p v-if="email" class="text-[clamp(1.375rem,2.2vw,2rem)] leading-snug font-bold text-balance">
            {{ S['footer.emailPrefix'] }}
            <a
              :href="`mailto:${email}`"
              class="rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary"
              >{{ email }}</a
            >
          </p>
          <p v-if="claim.head" class="text-lg font-semibold text-balance">
            {{ claim.head }}
            <span v-if="claim.tail" class="whitespace-nowrap">{{ claim.tail }}</span>
          </p>
          <div class="mt-6 flex flex-wrap items-center justify-center gap-x-4 sm:mt-10 sm:gap-x-6">
            <!-- F47: Instagram first (R-F23: TikTok right after), as in the header; DOM order = visual order = Tab order. -->
            <a
              v-if="instagram"
              :href="instagram"
              target="_blank"
              rel="noopener"
              :aria-label="S['header.instagram']"
              class="grid size-11 place-items-center rounded-full transition-colors duration-200 hover:text-secondary"
            >
              <svg
                class="size-[1.875rem]"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="1.5"
                stroke-linecap="round"
                aria-hidden="true"
              >
                <rect x="3.5" y="3.5" width="17" height="17" rx="5" />
                <circle cx="12" cy="12" r="4" />
                <circle cx="17.2" cy="6.8" r="0.6" fill="currentColor" />
              </svg>
            </a>
            <a
              v-if="tiktok"
              :href="tiktok"
              target="_blank"
              rel="noopener"
              :aria-label="S['header.tiktok']"
              class="grid size-11 place-items-center rounded-full transition-colors duration-200 hover:text-secondary"
            >
              <svg class="size-6" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
                <path :d="TIKTOK_PATH" />
              </svg>
            </a>
            <NuxtLink to="/datenschutz" class="footer-link">{{ S['footer.privacy'] }}</NuxtLink>
            <NuxtLink to="/impressum" class="footer-link">{{ S['footer.imprint'] }}</NuxtLink>
            <!-- §6 footer.consent (F44, only when GA or custom code is configured): reopens the consent banner. -->
            <button v-if="consentAsked" type="button" class="footer-link cursor-pointer" @click="openConsent">
              {{ S['footer.consent'] }}
            </button>
            <!-- §5.10 (R-F8): the editor's footerLinks after the fixed legal links, same row, wraps
                 on phones (the R4 form-page links are editor links now). -->
            <NuxtLink
              v-for="(l, i) in footerLinks"
              :key="`f-${i}`"
              :to="l.href"
              :target="l.newTab ? '_blank' : undefined"
              :rel="l.newTab ? 'noopener noreferrer' : undefined"
              class="footer-link nav-editor"
              >{{ l.title }}</NuxtLink
            >
          </div>
        </div>
        <p aria-hidden="true" class="footer-decor hidden text-right lg:block">
          <template v-for="(group, i) in decorLines(S['footer.decor.right'])" :key="i"
            ><br v-if="i" />{{ group }}</template
          >
        </p>
      </div>
    </footer>

    <!-- §5.5 preview badge (R-F5): only while drafts are shown. Fixed bottom left above the smoke
         (z 1100/1250), below the skip link (1300) and the dialog's top layer. Dark purple on Yellow
         (--accent-foreground on --accent) 10.7:1; the exit link is ≥ 44 px with a dark focus ring
         (the site's Pink ring is 2.4:1 on Yellow) that stays inside the badge. A plain <a>: the full
         request lets the server middleware delete the cookie. Rendered by SSR and never animated, so
         no layout shift and nothing to switch off under reduced motion; the footer's bottom padding
         grows while it shows (in the bar's colour), so the footer links are never covered. -->
    <div
      v-if="previewActive"
      class="fixed bottom-3 left-3 z-[1280] flex max-w-[calc(100vw-1.5rem)] flex-wrap items-center gap-x-3 rounded-2xl bg-accent py-1.5 pr-1.5 pl-4 text-sm font-bold text-accent-foreground shadow-lg shadow-black/40 sm:text-base"
    >
      <p class="py-2">{{ S['preview.badge'] }}</p>
      <a
        href="?preview=off"
        class="-ml-2 inline-flex min-h-11 items-center rounded-xl px-3 underline decoration-2 underline-offset-4 transition-colors duration-200 hover:bg-accent-foreground/10 focus-visible:outline-accent-foreground motion-reduce:transition-none"
        >{{ S['preview.exit'] }}</a
      >
    </div>

    <ScrollSmoke v-if="motionOk" />
    <SmokeIntro v-if="smoke" :hold="!gateClosed" @done="smoke = false" />
    <AgeGate :enabled="ageGate" @closed="gateClosed = true" />
    <ConsentBanner v-if="consentAsked" :ga="GA_ID !== null" :custom="custom !== null" @height="bannerHeight = $event" />
  </div>
</template>

<script lang="ts">
// §6 footer.decor.*: "one word group per line" — the alpha's breaks (Snacks, / Drinks & / More and
// 24/7 / Premium / Stuff): a break after every space, except that "&" stays with the word before it.
const decorLines = (text: string) => text.replace(/ &/g, ' &').split(' ')
</script>

<style scoped>
@reference "../assets/main.css";

/* header.home / header.locations: Anton, Off White; hover underlines in Pink (non-text 3:1). */
.nav-link {
  @apply heading min-h-11 items-center rounded-full px-1.5 text-base tracking-[0.04em] text-foreground underline-offset-8 decoration-2 decoration-primary transition-colors duration-200 hover:underline min-[375px]:px-2 sm:text-xl lg:text-2xl;
}
/* §5.10 editor links: the current page keeps the hover underline (aria-current="page"). */
.nav-editor[aria-current='page'] {
  @apply underline;
}
.footer-link {
  @apply inline-flex min-h-11 items-center rounded-md px-1.5 text-lg font-bold underline-offset-4 decoration-2 decoration-primary hover:underline;
}
/* Decorative Modak words (§6 footer.decor.*), deliberately faint on the bar. */
.footer-decor {
  @apply flex-1 font-decor text-[clamp(2.75rem,4.6vw,5rem)] leading-[0.9] text-decor uppercase;
}
</style>
