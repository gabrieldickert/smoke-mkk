<script setup lang="ts">
// Impressum and Datenschutz (docs/PLAN.md §4.3 "Rebuild", §5.1 legalPage): heading and rich text
// from the backoffice, server-rendered. The body is editor HTML (trusted, from the backoffice only),
// so v-html; it gets the alpha's LegalView type (18 px, relaxed leading, Anton h2, underlined links)
// through the .legal-body rules below instead of per-element classes. The section numbers are part
// of the editor's text now (§5.1), not computed.
const { slug } = defineProps<{ slug: 'impressum' | 'datenschutz' }>()

const { data, error } = await useContent(slug)
// No text, no page: the error page (status code + link home) rather than an empty legal page.
if (error.value || !data.value) {
  throw createError({ statusCode: error.value?.statusCode ?? 502, fatal: true })
}
</script>

<template>
  <article class="mx-auto max-w-3xl px-4 py-16">
    <!-- F24: "Datenschutzerklärung" is one long word; hyphenation (lang="de") and break-words keep it
         inside a 320 px column (F34: Anton is condensed, so text-3xl fits there). -->
    <h1 class="heading text-3xl hyphens-auto break-words sm:text-5xl">{{ data?.heading }}</h1>
    <div class="legal-body mt-6 text-lg leading-relaxed" v-html="data?.body" />
  </article>
</template>

<style scoped>
@reference "../assets/main.css";

/* The alpha's LegalView look for editor HTML: Anton h2 (text-2xl, 3xl from sm) with 2.5 rem above
   every heading but the first, 0.75 rem between a heading and its text, the Impressum address
   unslanted, links underlined like the footer's mail link; long URLs break anywhere so the GitHub
   link stays inside a 320 px column. */
.legal-body :deep(h2),
.legal-body :deep(h3) {
  @apply heading mt-10 text-2xl sm:text-3xl;
}
.legal-body > :deep(:first-child) {
  @apply mt-0;
}
.legal-body :deep(p),
.legal-body :deep(address),
.legal-body :deep(ul),
.legal-body :deep(ol) {
  @apply mt-3;
}
.legal-body :deep(p + p) {
  @apply mt-6;
}
.legal-body :deep(address) {
  @apply not-italic;
}
.legal-body :deep(ul) {
  @apply list-disc pl-6;
}
.legal-body :deep(ol) {
  @apply list-decimal pl-6;
}
.legal-body :deep(a) {
  @apply rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 wrap-anywhere hover:decoration-primary;
}
</style>
