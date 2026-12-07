<script setup lang="ts">
// Impressum and Datenschutz (docs/PLAN.md §4.3 "Rebuild", §5.1 legalPage): heading and rich text
// from the backoffice, server-rendered. The body is editor HTML (trusted, from the backoffice only),
// so v-html; it gets the alpha's LegalView type (18 px, relaxed leading, Anton h2, underlined links)
// through the shared .rich-text rules in main.css instead of per-element classes. The section
// numbers are part of the editor's text now (§5.1), not computed.
import { fill, strings as S } from '~/utils/strings'

const { slug } = defineProps<{ slug: 'impressum' | 'datenschutz' }>()

const { data, error } = await useContent(slug)
// No text, no page: the error page (status code + link home) rather than an empty legal page.
if (error.value || !data.value) {
  throw createError({ statusCode: error.value?.statusCode ?? 502, fatal: true })
}
// PM after R-F4: `{heading} – Smoke MKK` for title and og:title.
const title = computed(() => fill(S['title.page'], { heading: data.value?.heading ?? '' }))
useSeoMeta({ title, ogTitle: title })
</script>

<template>
  <article class="mx-auto max-w-3xl px-4 py-16">
    <!-- F24: "Datenschutzerklärung" is one long word; hyphenation (lang="de") and break-words keep it
         inside a 320 px column (F34: Anton is condensed, so text-3xl fits there). -->
    <h1 class="heading text-3xl hyphens-auto break-words sm:text-5xl">{{ data?.heading }}</h1>
    <div class="rich-text mt-6 text-lg leading-relaxed" v-html="data?.body" />
  </article>
</template>
