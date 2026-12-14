<script setup lang="ts">
// §5.17 maintenance page (R-F19): rendered by app.vue instead of the layout while the gate answers
// 503, so there is no header, age gate, consent/tracking, smoke or map. Logo, the page's one <h1>,
// the editor's text (settings.maintenanceText, else §5.17's), and the legal floor (Impressum ·
// Datenschutz), as plain <a>: a full request, so the server answers those pages itself.
// ui-ux-pro-max: Empty States (a clear message instead of a blank screen), Color Contrast (Off
// White on the page background, links underlined, not colour-only), touch targets ≥ 44 px,
// Readable Font Size (18 px body), visible focus from the site's :focus-visible ring.
import { strings as S } from '~/utils/strings'

const { data: settings } = await useContent('settings')
const text = computed(() => settings.value?.maintenanceText || S['maintenance.text'])
useHead({ title: `${S['maintenance.title']} – Smoke MKK`, meta: [{ name: 'robots', content: 'noindex' }] })
const link =
  'inline-flex min-h-11 items-center rounded-md px-2 underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <main class="flex min-h-dvh flex-col items-center justify-center px-6 py-16 text-center">
    <img src="/brand/logo-vereinfacht.svg" :alt="S['header.logo.alt']" width="362" height="71" class="h-10 w-auto sm:h-14" />
    <h1 class="heading mt-12 text-[clamp(2.5rem,7vw,4.5rem)] leading-none text-balance">{{ S['maintenance.title'] }}</h1>
    <p class="mt-6 max-w-[36rem] text-lg leading-relaxed whitespace-pre-line text-pretty">{{ text }}</p>
    <nav class="mt-14 flex items-center gap-2 text-base font-bold">
      <a href="/impressum" :class="link">{{ S['footer.imprint'] }}</a>
      <span aria-hidden="true">·</span>
      <a href="/datenschutz" :class="link">{{ S['footer.privacy'] }}</a>
    </nav>
  </main>
</template>
