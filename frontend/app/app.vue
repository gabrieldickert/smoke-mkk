<script setup lang="ts">
// Default share image for every page (§5.10 "Share image"): crawlers want an absolute og:image, so it
// is built from the request's origin (Host header, which Caddy passes on; https via X-Forwarded-Proto).
// [slug].vue overrides it with the page's own share image.
import type { MaintenanceState } from '#shared/maintenance'
import { isOpenPage } from '#shared/maintenance'
import { strings as S } from '~/utils/strings'

const origin = useRequestURL().origin
useSeoMeta({ ogImage: `${origin}/logo.png`, twitterCard: 'summary' })

const { data: settings } = await useContent('settings')
// §5.17 R-F18: the editor's colours as one server-rendered :root override (here, not in the layout,
// so the maintenance page has them too), set tokens only; none set = no style tag. `:root.dark` because main.css keeps the tokens on `.dark` (same element, same
// specificity as `:root`), so the override wins whatever order the head renders the two in.
// Values are `#RRGGBB` only (checked in the settings mapper), so nothing else reaches the CSS.
const TOKENS = { accent: ['--logo-pink'], second: ['--logo-blue'], background: ['--background'], card: ['--card', '--popover'] } as const
// §5.17 R-F20: the backend prefills the CI colours; a value equal to its default counts as unset,
// so the prefilled settings leave the site pixel-identical (no style tag at all).
const CI_DEFAULTS = { accent: '#c4518f', second: '#6d88c2', background: '#12182a', card: '#142034' } as const
const colorCss = computed(() => {
  const c = settings.value?.colors
  const set = (k: keyof typeof TOKENS) => {
    const v = c?.[k]
    return v && v.toLowerCase() !== CI_DEFAULTS[k] ? v : null
  }
  const decls = (Object.keys(TOKENS) as (keyof typeof TOKENS)[]).flatMap((k) => {
    const v = set(k)
    return v ? TOKENS[k].map((t) => `${t}:${v}`) : []
  })
  // §5.17 (PM after R-F18): the navy-derived tokens follow only when the background is set (and,
  // R-F20, differs from the CI default), so the CI look stays exact. Formulas verbatim from §5.17.
  const bg = set('background')
  if (bg) {
    const blue = (pct: number) => `color-mix(in srgb, ${bg} ${pct}%, var(--logo-blue))`
    const white = (pct: number) => `color-mix(in srgb, ${bg} ${pct}%, white)`
    decls.push(
      `--bar:color-mix(in srgb, ${bg} 75%, black)`,
      `--hero-top:${white(92)}`,
      `--hero-mid:${blue(85)}`,
      `--hero-bottom:${blue(80)}`,
      `--decor:${white(90)}`,
      `--wordmark:${white(90)}`,
      ...['--muted', '--border', '--input', '--map-tint'].map((t) => `${t}:${blue(70)}`),
    )
  }
  return decls.length ? `:root.dark{${decls.join(';')}}` : ''
})
useHead(() => ({ style: colorCss.value ? [{ key: 'site-colors', textContent: colorCss.value }] : [] }))

// §5.17 maintenance mode (R-F19): the Nitro gate (server/middleware/maintenance.ts) decides per
// request; SSR hands the state to the client. Locked → the standalone maintenance page instead of
// the layout on every route but the legal pages (client navigation included, so nothing renders
// past the gate); pass → the slim bar above the page.
const maintenance = useState<MaintenanceState>('maintenance', () =>
  import.meta.server ? ((useRequestEvent()?.context.maintenance as MaintenanceState | undefined) ?? null) : null,
)
const route = useRoute()
const locked = computed(() => maintenance.value === 'locked' && !isOpenPage(route.path))
</script>

<template>
  <!-- Pass bar: Dark purple on Yellow (--accent-foreground on --accent) 10.7:1 like the preview
       badge; a plain <a>, so the server deletes the cookie; the exit link ≥ 44 px with a dark ring. -->
  <div
    v-if="maintenance === 'pass'"
    class="flex flex-wrap items-center justify-center gap-x-3 bg-accent px-4 text-center text-sm font-bold text-accent-foreground sm:text-base"
  >
    <p class="py-2">{{ S['maintenance.bar'] }}</p>
    <a
      href="/?smk_pass=end"
      class="inline-flex min-h-11 items-center rounded-xl px-3 underline decoration-2 underline-offset-4 transition-colors duration-200 hover:bg-accent-foreground/10 focus-visible:outline-accent-foreground motion-reduce:transition-none"
      >{{ S['preview.exit'] }}</a
    >
  </div>
  <MaintenancePage v-if="locked" />
  <NuxtLayout v-else>
    <NuxtPage />
  </NuxtLayout>
</template>
