<script setup lang="ts">
// Unknown paths (docs/PLAN.md §4.3 "Rebuild", §6 notFound.*): a 404 page inside the normal layout,
// so header, footer and the legal links stay reachable (CLAUDE.md §5.5). Other errors (a legal page
// whose text Umbraco could not deliver) show the status code with the same link home: §6 has no
// generic error string yet (reported to the PM, not coined here).
import type { NuxtError } from '#app'
import { strings as S } from '~/utils/strings'

const props = defineProps<{ error: NuxtError }>()
const notFound = computed(() => props.error.statusCode === 404)
useHead({ title: () => (notFound.value ? S['notFound.title'] : String(props.error.statusCode)) })
</script>

<template>
  <NuxtLayout>
    <article class="mx-auto max-w-3xl px-4 py-16">
      <h1 class="heading text-3xl hyphens-auto break-words sm:text-5xl">
        {{ notFound ? S['notFound.title'] : error.statusCode }}
      </h1>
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
