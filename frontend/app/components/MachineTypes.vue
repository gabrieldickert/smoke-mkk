<script setup lang="ts">
// What's inside? (docs/PLAN.md §4.3 "Website draft" 5, F37): one section, one carousel: the teaser,
// then the machine types in the `home` node's machineSlides order (§5.1; seeded Bunt, Grün, Pink,
// Blau, Gelb). Titles and leads are editor text (insideTitle/insideLead, machineSlide.title/lead);
// colour, frame, picture, alt text and screen icons follow the slide's `color` key. No carousel
// library: one index, CSS for the rest.
//
// Rotation (owner, 2026-12-06): next slide every 4 s (ROTATION_MS) with the slide transition, pauses on hover and
// keyboard focus, never under reduced motion, only on screen: all in rotation.ts (shared with the
// word slider). No pause/play button here (owner, 2026-12-06): the first arrow click stops the
// rotation for good, which is the WCAG 2.2.2 stop mechanism. The
// status line is aria-live="off" while rotating and "polite" once stopped, so a screen reader is
// not interrupted every 4 s.
import { computed, ref, useId } from 'vue'
import { useRotation } from '~/utils/rotation'
import { fill, machineColourWord, strings as S } from '~/utils/strings'
import type { MachineSlide } from '#shared/types/content'

// rule: the closing section rule; off when this is the page's last section (§5.6, R-F6: the
// footer bar follows, and the spacing comes from the bottom padding instead).
const props = withDefaults(defineProps<{ title: string; lead: string; slides: MachineSlide[]; rule?: boolean }>(), {
  rule: true,
})

type Icon = 'vape' | 'bag' | 'cup'
interface Slide {
  key: string
  title: string
  lead: string[]
  color: string // title-independent slide colour: lead, chevron, screen icon
  frame?: string // machine slides: the frame (CSS background)
  img: string
  alt: string
  icons?: Icon[]
}

// Look per colour key (F37); a key not listed here is skipped (an editor cannot pick one: Dropdown).
const LOOK: Record<string, Pick<Slide, 'color' | 'frame' | 'icons'>> = {
  bunt: {
    color: 'var(--foreground)',
    frame:
      'linear-gradient(90deg, var(--logo-blue), var(--logo-purple), var(--logo-pink), var(--logo-yellow))',
    icons: ['vape', 'bag'],
  },
  gruen: { color: 'var(--kiosk-green)', frame: 'var(--kiosk-green)', icons: ['vape'] },
  pink: { color: 'var(--primary)', frame: 'var(--primary)', icons: ['vape', 'bag'] },
  // §4.3: the kiosk blue is too dark for text; it stays the frame
  blau: { color: 'var(--logo-blue)', frame: 'var(--kiosk-blue)', icons: ['cup'] },
  gelb: { color: 'var(--kiosk-yellow)', frame: 'var(--kiosk-yellow)', icons: ['bag'] },
}

// §6 machines.*.lead is two lines (`… outdoor` / `an verschiedenen Standorten`); the stored text
// may carry the break as a line break or as " / ". Without one, text-balance splits it.
const lines = (lead: string) =>
  lead
    .split(/\s+\/\s+|\n/)
    .map((l) => l.trim())
    .filter(Boolean)

const SLIDES: Slide[] = [
  {
    key: 'teaser',
    title: props.title,
    lead: lines(props.lead),
    color: 'var(--primary)',
    img: '/brand/automat-teaser.webp',
    alt: S['inside.photoAlt'],
  },
  ...props.slides
    .filter((m) => LOOK[m.color])
    .map((m, i) => ({
      key: `${m.color}-${i}`,
      title: m.title,
      lead: lines(m.lead),
      ...LOOK[m.color]!,
      img: `/brand/automat-${m.color}.webp`,
      alt: fill(S['machines.alt'], { farbe: machineColourWord[m.color] ?? '' }),
    })),
]
const root = ref<HTMLElement | null>(null)
const { index, dir, playing, step, slideClass, listeners } = useRotation(SLIDES.length, root)
const current = computed(() => SLIDES[index.value]!)
const status = computed(() =>
  fill(S['machines.status'], { i: index.value + 1, n: SLIDES.length, title: current.value.title }),
)

const gradientId = `machine-icon-${useId()}`
const stroke = (s: Slide) => (s.key.startsWith('bunt') ? `url(#${gradientId})` : 'currentColor')
</script>

<template>
  <section
    ref="root"
    aria-roledescription="Karussell"
    :aria-label="title"
    class="relative overflow-x-clip pt-[clamp(4.5rem,7.8vw,7rem)] text-center"
    :class="{ 'pb-16': !rule }"
    :style="{ '--slide-dir': dir }"
    v-on="listeners"
  >
    <!-- Faint wordmark silhouette behind the picture (draft ≈ #131F34, a CSS mask of the header
         wordmark), decorative. -->
    <div aria-hidden="true" class="wordmark-silhouette" />

    <!-- Heading area: every slide's title, lead and chevron share one grid cell, so the area is
         as tall as the tallest slide and the picture and arrows below never jump. Only the
         current slide is visible (and in the accessibility tree: visibility hidden); a change
         slides (main.css .slide-in/.slide-out), clipped to this area. -->
    <div class="relative mx-auto grid max-w-[82rem] overflow-x-clip px-4 sm:px-6">
      <div
        v-for="(s, i) in SLIDES"
        :key="s.key"
        :class="slideClass(i)"
        class="col-start-1 row-start-1 flex flex-col items-center"
        :style="{ color: s.color }"
      >
        <h2 class="heading text-[clamp(2.75rem,6vw,6rem)] leading-none text-balance text-foreground">
          {{ s.title }}
        </h2>
        <p class="kicker mt-5 text-[clamp(1.1875rem,1.6vw,1.5rem)] leading-[1.35] tracking-[0.08em] text-balance">
          <template v-for="(line, l) in s.lead" :key="l"
            ><span class="block">{{ line }}</span></template
          >
        </p>
        <svg
          aria-hidden="true"
          class="mt-auto shrink-0 pt-4"
          width="44"
          height="48"
          viewBox="0 -18 44 48"
          fill="none"
          stroke="currentColor"
          stroke-width="2"
        >
          <path d="M2 4l20 14L42 4" />
          <path d="M2 14l20 14 20-14" />
        </svg>
      </div>
    </div>

    <div class="relative mt-5 flex items-center justify-center gap-[clamp(0.25rem,7vw,9.375rem)] px-2">
      <button type="button" :aria-label="S['machines.prev']" class="carousel-arrow" @click="step(-1)">
        <svg viewBox="0 0 26 30" fill="currentColor" aria-hidden="true"><path d="M0 15 26 0v30z" /></svg>
      </button>

      <!-- All six pictures in one cell (same box: frame and teaser are both ≈ 1 : 1.4), the
           current one visible. Frame = CSS (slide colour, the logo gradient for Bunt); the screen
           icon is an inline SVG on a dark glass over the machine's window, as drawn in the draft
           (the originals show the empty shelves there). The picture takes what the arrows and gaps
           leave (flex-1, at most 548 px), so the row never outgrows the viewport (R-F3: at 375 px
           the next arrow reached 377 px with the old fixed 100vw − 8.5rem width). -->
      <div class="grid max-w-[34.25rem] min-w-0 flex-1 overflow-x-clip">
        <div
          v-for="(s, i) in SLIDES"
          :key="s.key"
          :class="slideClass(i)"
          class="col-start-1 row-start-1"
          :style="{ color: s.color }"
        >
          <img
            v-if="!s.frame"
            :src="s.img"
            :alt="s.alt"
            width="980"
            height="1372"
            loading="lazy"
            class="block h-auto w-full rounded-[min(2.8125rem,10vw)]"
          />
          <div v-else class="machine-frame" :style="{ background: s.frame }">
            <div class="relative">
              <img :src="s.img" :alt="s.alt" width="929" height="1543" loading="lazy" class="block h-auto w-full" />
              <div aria-hidden="true" class="machine-glass">
                <svg
                  viewBox="0 0 120 120"
                  fill="none"
                  :stroke="stroke(s)"
                  stroke-width="2.6"
                  stroke-linecap="round"
                  stroke-linejoin="round"
                  class="w-[62%]"
                >
                  <defs v-if="s.key.startsWith('bunt')">
                    <linearGradient :id="gradientId" gradientUnits="userSpaceOnUse" x1="20" y1="0" x2="104" y2="0">
                      <stop offset="0" style="stop-color: var(--logo-blue)" />
                      <stop offset="0.35" style="stop-color: var(--logo-purple)" />
                      <stop offset="0.7" style="stop-color: var(--logo-pink)" />
                      <stop offset="1" style="stop-color: var(--logo-yellow)" />
                    </linearGradient>
                  </defs>
                  <!-- vape pod (+ sparks); alone it sits in the middle, next to the bag on the left -->
                  <g
                    v-if="s.icons?.includes('vape')"
                    :transform="s.icons.length > 1 ? 'translate(-8 0)' : 'translate(20 0)'"
                  >
                    <path d="M33 33c0-10 3-15 7-15s7 5 7 15v63c0 4-3 6-7 6s-7-2-7-6z" />
                    <path d="M33 38c4 4 10 4 14 0" />
                    <path d="M40 82v9" />
                    <path v-if="s.icons.length === 1" d="M54 26l6-9M57 33l9-5M58 41l9 0" />
                  </g>
                  <!-- snack bag with chips (+ sparks) -->
                  <g
                    v-if="s.icons?.includes('bag')"
                    :transform="s.icons.length > 1 ? 'translate(0 0)' : 'translate(-22 0)'"
                  >
                    <path d="M62 46l5-4 5 4 5-4 5 4 5-4 5 4 5-4 4 4-4 50c-10 4-24 4-33 0z" />
                    <path d="M64 54c10 3 24 3 34 0" />
                    <path d="M80 98c2-10 12-15 22-11-1 9-10 15-22 11z" />
                    <path d="M89 87c4-7 12-9 18-5" />
                    <path d="M96 28l3-9M103 33l8-5M104 41l8 0" />
                  </g>
                  <!-- drink cup with lid and straw -->
                  <g v-if="s.icons?.includes('cup')">
                    <path d="M40 42c4-12 36-12 40 0z" />
                    <path d="M38 42h44" />
                    <path d="M42 46l6 56h24l6-56" />
                    <path d="M62 32l8-20h9" />
                    <path d="M46 64h28" />
                    <path d="M86 26l6-8M89 34l9-4" />
                  </g>
                </svg>
              </div>
            </div>
          </div>
        </div>
      </div>

      <button type="button" :aria-label="S['machines.next']" class="carousel-arrow" @click="step(1)">
        <svg viewBox="0 0 26 30" fill="currentColor" aria-hidden="true"><path d="M26 15 0 0v30z" /></svg>
      </button>
    </div>

    <p class="sr-only" :aria-live="playing ? 'off' : 'polite'" aria-atomic="true">{{ status }}</p>

    <div v-if="rule" class="mx-auto max-w-[82rem] px-4 sm:px-6">
      <hr class="mt-[clamp(4.5rem,8.3vw,7.5rem)] border-0 border-t border-foreground" />
    </div>
  </section>
</template>

<style scoped>
@reference "../assets/main.css";

/* slider-style arrows: ≥ 44 px, filled triangles as in the draft, Pink on hover (non-text 4.1:1). */
.carousel-arrow {
  @apply grid size-11 shrink-0 place-items-center rounded-full text-foreground transition-colors duration-200 hover:text-primary sm:size-12;
}
.carousel-arrow svg {
  @apply h-[1.375rem] w-auto sm:h-[1.875rem];
}

/* Coloured frame around the machine (draft: ≈ 42 px radius, the machine at ≈ 71 % of the frame
   width, a little more room above than below). Padding % is of the width, so it scales. */
.machine-frame {
  border-radius: min(2.625rem, 10vw);
  padding: 12.8% 14.6% 9.9%;
}

/* Dark glass over the machine's window (measured on the originals: 3.0–74.4 % across, 2.0–65.3 %
   down, above "Na was darf's sein?"), the screen icon centred on it. */
.machine-glass {
  position: absolute;
  left: 3%;
  top: 2%;
  width: 71.4%;
  height: 63.3%;
  display: grid;
  place-items: center;
  background:
    linear-gradient(135deg, rgb(255 255 255 / 0.06) 0 46%, transparent 46%),
    var(--machine-glass);
}

/* Faint wordmark silhouette (draft), behind picture and arrows, a CSS mask of the header wordmark. */
.wordmark-silhouette {
  position: absolute;
  inset-inline: 4%;
  top: 46%;
  height: clamp(8rem, 29vw, 26rem);
  background: var(--wordmark);
  -webkit-mask: url("/brand/logo-vereinfacht.svg") center / contain no-repeat;
  mask: url("/brand/logo-vereinfacht.svg") center / contain no-repeat;
  pointer-events: none;
}
</style>
