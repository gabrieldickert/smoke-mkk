<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { bannerOpen, consent, setConsent } from '~/utils/analytics'
import { strings as S } from '~/utils/strings'

// Consent banner (docs/PLAN.md §4.3 F44 "Consent banner on the page, independent of the 18+
// dialog"): mounted by the layout only when GA (settings.gaMeasurementId) or custom code (§5.11) is configured. A non-modal region at the bottom, from
// the first paint while there is no valid decision, on every route; it does not wait for the age
// answer (the 18+ dialog is a native modal in the top layer, so the banner simply sits under its
// backdrop). Both choices are equal: same pill, same size, side by side from sm, stacked below;
// neither pre-focused. Reopened from the footer, the current choice carries aria-pressed and a
// check (no extra copy). Opens after hydration (analytics.ts initAnalytics): the stored decision is
// only known in the browser. It reports its height, so the layout pads the page by it and the footer links
// are never covered (ui-ux-pro-max "Sticky Navigation", "Focus Not Obscured (Minimum)").
const emit = defineEmits<{ height: [px: number] }>()
// §6 "Consent copy for custom code": the texts name what actually loads. GA only keeps the
// original copy; custom code alone uses *.custom; both use title.custom + body.both.
const props = defineProps<{ ga: boolean; custom: boolean }>()
const title = computed(() => (props.custom ? S['consent.title.custom'] : S['consent.title']))
const body = computed(() =>
  !props.custom ? S['consent.body'] : props.ga ? S['consent.body.both'] : S['consent.body.custom'],
)

// The stored choice whenever the banner (re)opens; null = none yet or expired.
const current = ref<boolean | null>(null)
watch(bannerOpen, (open) => open && (current.value = consent()), { immediate: true })

const box = ref<HTMLElement | null>(null)
let observer: ResizeObserver | null = null // browser only: created on mount
onMounted(() => {
  observer = new ResizeObserver(([e]) => emit('height', e?.borderBoxSize[0]?.blockSize ?? 0))
  if (box.value) observer.observe(box.value)
})
watch(box, (el, old) => {
  if (old) observer?.unobserve(old)
  if (el) observer?.observe(el)
  else emit('height', 0)
})
onUnmounted(() => observer?.disconnect())

const CHOICES = [
  { value: true, text: S['consent.accept'] },
  { value: false, text: S['consent.necessary'] },
]
// Off White on --background 15:1; Pink edge 4.4:1 (non-text ≥ 3:1).
const choice =
  'inline-flex min-h-11 w-full cursor-pointer items-center justify-center gap-2 rounded-full border-2 border-primary bg-background px-4 py-2 text-base font-extrabold text-foreground transition-colors duration-200 hover:bg-primary/15'
const textLink =
  'rounded-md font-bold underline decoration-primary decoration-2 underline-offset-4'
</script>

<template>
  <!-- Phones: compact (text-sm, details collapsed) and at most 60 % of the screen, scrolling inside.
       z above the map and the scroll smoke, below the sticky header. -->
  <section
    v-if="bannerOpen"
    ref="box"
    role="region"
    aria-labelledby="consent-title"
    class="fixed inset-x-0 bottom-0 z-[1150] max-h-[60svh] overflow-y-auto overscroll-contain border-t-2 border-foreground bg-background text-foreground sm:max-h-[85svh]"
  >
    <div
      class="mx-auto max-w-3xl px-4 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:px-6 sm:pt-4 sm:pb-4"
    >
      <h2 id="consent-title" class="text-lg font-extrabold">{{ title }}</h2>
      <p class="mt-1 text-sm leading-relaxed sm:text-base">
        {{ body }}
      </p>
      <div class="flex flex-wrap items-start gap-x-5 text-sm">
        <!-- The summary keeps its native marker; py-3 on a 20 px line = a 44 px target. -->
        <details class="min-w-0 flex-1 basis-56">
          <summary :class="[textLink, 'cursor-pointer py-3']">{{ S['consent.details.summary'] }}</summary>
          <p v-if="ga" class="pb-2 leading-relaxed text-muted-foreground">
            {{ S['consent.details.ga'] }}
          </p>
          <p v-if="custom" class="pb-2 leading-relaxed text-muted-foreground">
            {{ S['consent.details.custom'] }}
          </p>
        </details>
        <NuxtLink to="/datenschutz" :class="[textLink, 'inline-flex min-h-11 items-center']">{{
          S['footer.privacy']
        }}</NuxtLink>
      </div>
      <div class="mt-1 grid gap-2 sm:grid-cols-2 sm:gap-3">
        <button
          v-for="c in CHOICES"
          :key="c.text"
          type="button"
          :class="choice"
          :aria-pressed="current === null ? undefined : current === c.value"
          @click="setConsent(c.value)"
        >
          <svg
            v-if="current === c.value"
            class="size-4 shrink-0"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            stroke-width="3"
            stroke-linecap="round"
            stroke-linejoin="round"
            aria-hidden="true"
          >
            <path d="M5 12.5 10 17.5 19 7" />
          </svg>
          {{ c.text }}
        </button>
      </div>
    </div>
  </section>
</template>
