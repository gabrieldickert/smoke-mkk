<script setup lang="ts">
// Error page inside the normal layout, so header, footer and the legal links stay reachable
// (CLAUDE.md §5.5). Unknown paths: §6 notFound.title; every other status (e.g. a legal page whose
// text Umbraco could not deliver): §6 error.title (R-F2). Both with notFound.link home.
import type { NuxtError } from '#app'
import type { MaintenanceState } from '#shared/maintenance'
import { isOpenPage } from '#shared/maintenance'
import { fill, strings as S } from '~/utils/strings'

const props = defineProps<{ error: NuxtError }>()
const title = computed(() => S[props.error.statusCode === 404 ? 'notFound.title' : 'error.title'])
// PM after R-F4: `{title} – Smoke MKK` for title and og:title.
const pageTitle = computed(() => fill(S['title.page'], { heading: title.value }))
useSeoMeta({ title: pageTitle, ogTitle: pageTitle })

// §5.17 (R-F22): while the gate is locked an error or 404 shows the maintenance page with its 503,
// not the site's layout (the legal pages keep their own error page). State: app/plugins/maintenance.ts.
const maintenance = useState<MaintenanceState>('maintenance')
const route = useRoute()
const locked = computed(() => maintenance.value === 'locked' && !isOpenPage(route.path))
if (import.meta.server && locked.value) {
  const event = useRequestEvent()
  if (event) setResponseStatus(event, 503, 'Service Unavailable')
}
</script>

<template>
  <MaintenancePage v-if="locked" />
  <NuxtLayout v-else>
    <article class="mx-auto max-w-3xl px-4 py-16">
      <h1 class="heading text-3xl hyphens-auto break-words sm:text-5xl">{{ title }}</h1>
      <p class="mt-6 text-lg leading-relaxed">
        <a
          href="/"
          class="rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary"
          @click.exact.prevent="clearError({ redirect: '/' })"
          >{{ S['notFound.link'] }}</a
        >
      </p>
    </article>
  </NuxtLayout>
</template>
