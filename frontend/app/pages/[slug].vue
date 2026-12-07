<script setup lang="ts">
// The four form pages (docs/PLAN.md §5.4 formPage, §9.1 R-F4): /standortpartner, /grosshandel,
// /kontakt, /karriere — one dynamic page. Heading, intro (editor rich text) and meta description
// come from the Delivery API on the server (SSR); formKind picks the form. Any other single-segment
// path that is not a formPage answers 404 (error.vue, notFound.*). /karriere also lists the active
// jobs above the form (title, place · scope, body); without one it shows jobs.empty as a mailto
// link to the contact address and no form.
import type { FormPageContent } from '#shared/types/content'
import { fill, strings as S } from '~/utils/strings'

const route = useRoute()
const slug = String(route.params.slug ?? '')

const { data: page, error } = await useFetch<FormPageContent>(`/api/_content/form/${encodeURIComponent(slug)}`, {
  key: `form-${slug}`,
  retry: 0,
})
if (error.value || !page.value) {
  throw createError({ statusCode: error.value?.statusCode === 404 ? 404 : 502, fatal: true })
}

const isJobs = page.value.formKind === 'application'
const { data: jobs } = isJobs ? await useContent('jobs') : { data: ref(null) }
const { data: settings } = await useContent('settings')
const contactEmail = computed(() => settings.value?.contactEmail ?? '')

// PM after R-F4: `{heading} – Smoke MKK` for title and og:title.
const title = computed(() => fill(S['title.page'], { heading: page.value?.heading ?? '' }))
useSeoMeta({
  title,
  description: () => page.value?.metaDescription || undefined,
  ogTitle: title,
  ogDescription: () => page.value?.metaDescription || undefined,
})

const link =
  'rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <article v-if="page" class="mx-auto max-w-3xl px-4 py-16">
    <h1 class="heading text-3xl hyphens-auto break-words text-balance sm:text-5xl">{{ page.heading }}</h1>
    <!-- Editor rich text (trusted, from the backoffice only), the legal pages' type (.rich-text). -->
    <div v-if="page.intro" class="rich-text mt-6 text-lg leading-relaxed" v-html="page.intro" />

    <template v-if="page.formKind === 'application'">
      <!-- Active jobs above the form; each a card: title (h2), place · scope, body. -->
      <ul v-if="jobs?.length" class="mt-10 space-y-6">
        <li v-for="job in jobs" :key="job.id" class="rounded-card border border-edge bg-card px-6 py-8 sm:px-10">
          <h2 class="heading text-2xl break-words sm:text-3xl">{{ job.title }}</h2>
          <p v-if="job.place || job.scope" class="mt-2 text-base font-semibold text-muted-foreground">
            {{ [job.place, job.scope].filter(Boolean).join(' · ') }}
          </p>
          <div v-if="job.body" class="rich-text mt-4 text-lg leading-relaxed" v-html="job.body" />
        </li>
      </ul>
      <p v-else class="mt-10 text-lg leading-relaxed">
        <a v-if="contactEmail" :href="`mailto:${contactEmail}`" :class="link">{{ S['jobs.empty'] }}</a>
        <template v-else>{{ S['jobs.empty'] }}</template>
      </p>
      <ApplicationForm v-if="jobs?.length" :jobs="jobs" class="mt-10" />
    </template>
    <PartnerForm v-else-if="page.formKind === 'partner'" class="mt-10" />
    <WholesaleForm v-else-if="page.formKind === 'wholesale'" class="mt-10" />
    <ContactForm v-else class="mt-10" />
  </article>
</template>
