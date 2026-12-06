<script setup lang="ts">
import { useReducedMotion } from 'motion-v'
import { ref } from 'vue'
import { useRoute } from 'vue-router'
import AgeGate from './components/AgeGate.vue'
import ScrollSmoke from './components/ScrollSmoke.vue'
import SmokeIntro from './components/SmokeIntro.vue'
import ConsentBanner from './components/ConsentBanner.vue'
import { GA_ID, openConsent, startAnalytics } from './analytics'

const route = useRoute()
const year = new Date().getFullYear() // §6 footer.claim
const reduceMotion = useReducedMotion()
const INSTAGRAM = 'https://www.instagram.com/smoke.mkk'

// Smoke (docs/PLAN.md §4.3): the intro once per full page load and the scroll smoke — neither under
// reduced motion (checked synchronously, so they are never even mounted). The intro holds until
// AgeGate reports the gate closed.
const motionOk = !window.matchMedia('(prefers-reduced-motion: reduce)').matches
const smoke = ref(motionOk)
const gateClosed = ref(false)

// F44: GA4 only when configured and consented. While the consent banner shows, the page is padded
// by its height, so the footer links are never covered.
startAnalytics()
const bannerHeight = ref(0)

const scrollBehavior = (): ScrollBehavior => (reduceMotion.value ? 'auto' : 'smooth')

// Already on /#standorte: the router sees a duplicate navigation and does not scroll again,
// so scroll here (the section's scroll-margin keeps it clear of the header).
function toLocations(e: MouseEvent) {
  if (route.path !== '/' || route.hash !== '#standorte') return
  e.preventDefault()
  document
    .getElementById('standorte')
    ?.scrollIntoView({ behavior: scrollBehavior(), block: 'start' })
}

// header.home and the wordmark: / at the top. Already on / (no hash) the router ignores the
// duplicate navigation, so scroll up here; from /#… or another page the router does it (router.ts).
function toTop(e: MouseEvent) {
  if (route.fullPath !== '/') return
  e.preventDefault()
  window.scrollTo({ top: 0, behavior: scrollBehavior() })
}

// header.contact → the footer (#kontakt) on every page. Focus follows (like the hero CTA and
// #standorte), so the next Tab continues in the footer, not back in the header.
function toContact() {
  const footer = document.getElementById('kontakt')
  footer?.scrollIntoView({ behavior: scrollBehavior(), block: 'start' })
  footer?.focus({ preventScroll: true })
}
</script>

<template>
  <div class="flex min-h-svh flex-col" :style="bannerHeight ? { paddingBottom: `${bannerHeight}px` } : undefined">
    <a
      href="#main"
      class="sr-only rounded-full bg-primary text-[1.1875rem] font-extrabold text-primary-foreground focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-[1300] focus:px-5 focus:py-2.5"
      >Zum Inhalt springen</a
    >
    <!-- Header (docs/PLAN.md §4.3 "Website draft" 1, F36): the draft's #0E0F18 bar, 86 px from lg
         (--header-h in main.css), 64 px below. Wordmark left (F35 vector, 362:71); right Instagram,
         Home, Standorte (Anton, Off White) and the Kontakt pill (Pink, dark purple Anton 24 px: the
         large-text rule for 4.4:1). WhatsApp waits for the owner's number (§10). Below sm one row
         cannot hold all five: Instagram (also in the footer) and Home (the wordmark goes to the same
         place) start at sm, and the paddings tighten below 375 px so wordmark + Standorte + Kontakt
         fit at 320 px. Hover: a Pink underline, so the text stays Off White at every size. -->
    <header class="sticky top-0 z-[1200] bg-bar">
      <div
        class="mx-auto flex h-16 max-w-[90rem] items-center justify-between gap-2 px-2 min-[375px]:px-4 lg:h-[5.375rem] lg:px-[clamp(1rem,4vw,3.5rem)]"
      >
        <RouterLink to="/" class="inline-flex min-h-11 shrink-0 items-center rounded-lg" @click="toTop">
          <img
            src="/brand/logo-vereinfacht.svg"
            alt="Smoke MKK"
            width="362"
            height="71"
            class="h-5 w-auto min-[375px]:h-6 sm:h-8 lg:h-12"
          />
        </RouterLink>
        <nav class="flex items-center gap-0.5 min-[375px]:gap-1 sm:gap-2 lg:gap-7">
          <a
            :href="INSTAGRAM"
            target="_blank"
            rel="noopener"
            aria-label="Instagram"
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
          <RouterLink to="/" class="nav-link hidden sm:inline-flex" @click="toTop">Home</RouterLink>
          <RouterLink
            :to="{ path: '/', hash: '#standorte' }"
            class="nav-link inline-flex"
            @click="toLocations"
            >Standorte</RouterLink
          >
          <a
            href="#kontakt"
            class="heading inline-flex h-11 items-center rounded-full bg-primary px-3 text-2xl leading-none tracking-[0.04em] text-primary-foreground transition duration-200 hover:brightness-110 min-[375px]:px-4 lg:px-12"
            @click.exact.prevent="toContact"
            >Kontakt</a
          >
        </nav>
      </div>
    </header>

    <main id="main" tabindex="-1" class="flex-1 focus:outline-none">
      <RouterView v-slot="{ Component }">
        <Transition name="fade" mode="out-in">
          <component :is="Component" />
        </Transition>
      </RouterView>
    </main>

    <!-- Footer (docs/PLAN.md §4.3 "Website draft" 8, F36): #kontakt, the #0E0F18 bar. Centre:
         footer.email (mailto), footer.claim, then Instagram · Datenschutz · Impressum (F47). Left and right
         the decorative Modak words (aria-hidden, one word group per line, from lg: below that they
         would squeeze the centre). Focusable (-1) so header.contact can move focus here. -->
    <footer
      id="kontakt"
      tabindex="-1"
      class="scroll-mt-[var(--header-h)] bg-bar px-6 py-16 focus:outline-none lg:px-[clamp(1.5rem,5vw,4.75rem)] lg:py-24"
    >
      <div class="mx-auto flex max-w-[90rem] items-center justify-between gap-10">
        <p aria-hidden="true" class="footer-decor hidden lg:block">
          Snacks,<br />Drinks &amp;<br />More
        </p>
        <div class="flex min-w-0 flex-1 flex-col items-center gap-4 text-center lg:flex-none">
          <p class="text-[clamp(1.375rem,2.2vw,2rem)] leading-snug font-bold text-balance">
            E-Mail:
            <a
              href="mailto:info@smokemkk.de"
              class="rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary"
              >info@smokemkk.de</a
            >
          </p>
          <p class="text-lg font-semibold text-balance">
            &copy; {{ year }} Smoke MKK&nbsp;-
            <span class="whitespace-nowrap">Vapes, Drinks, Snacks &amp; More!</span>
          </p>
          <div class="mt-6 flex flex-wrap items-center justify-center gap-x-4 sm:mt-10 sm:gap-x-6">
            <!-- F47: Instagram first, as in the header; DOM order = visual order = Tab order. -->
            <a
              :href="INSTAGRAM"
              target="_blank"
              rel="noopener"
              aria-label="Instagram"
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
            <RouterLink to="/datenschutz" class="footer-link">Datenschutz</RouterLink>
            <RouterLink to="/impressum" class="footer-link">Impressum</RouterLink>
            <!-- §6 footer.consent (F44, only when GA is configured): reopens the consent banner. -->
            <button v-if="GA_ID" type="button" class="footer-link cursor-pointer" @click="openConsent">
              Cookie-Einstellungen
            </button>
          </div>
        </div>
        <p aria-hidden="true" class="footer-decor hidden text-right lg:block">
          24/7<br />Premium<br />Stuff
        </p>
      </div>
    </footer>

    <ScrollSmoke v-if="motionOk" />
    <SmokeIntro v-if="smoke" :hold="!gateClosed" @done="smoke = false" />
    <AgeGate @closed="gateClosed = true" />
    <ConsentBanner v-if="GA_ID" @height="bannerHeight = $event" />
  </div>
</template>

<style scoped>
@reference "./assets/main.css";

/* header.home / header.locations: Anton, Off White; hover underlines in Pink (non-text 3:1). */
.nav-link {
  @apply heading min-h-11 items-center rounded-full px-1.5 text-base tracking-[0.04em] text-foreground underline-offset-8 decoration-2 decoration-primary transition-colors duration-200 hover:underline min-[375px]:px-2 sm:text-xl lg:text-2xl;
}
.footer-link {
  @apply inline-flex min-h-11 items-center rounded-md px-1.5 text-lg font-bold underline-offset-4 decoration-2 decoration-primary hover:underline;
}
/* Decorative Modak words (§6 footer.decor.*), deliberately faint on the bar. */
.footer-decor {
  @apply flex-1 font-decor text-[clamp(2.75rem,4.6vw,5rem)] leading-[0.9] text-decor uppercase;
}
</style>
