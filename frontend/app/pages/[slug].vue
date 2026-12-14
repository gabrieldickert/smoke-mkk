<script setup lang="ts">
// One dynamic page for every single-segment editor route (docs/PLAN.md §5.10, R-F8), read by route
// and answered by type:
// - formPage (§5.4, R-F4): /standortpartner, /grosshandel, /kontakt, /karriere. Heading, intro (editor
//   rich text) and meta description from the Delivery API on the server (SSR); formKind picks the
//   form. /karriere also lists the active jobs above the form (title, place · scope, body); without
//   one it shows jobs.empty as a mailto link to the contact address and no form.
// - contentPage (§5.10): an editor page (FAQ, Über uns …), rendered like the legal pages: heading
//   (node name) and rich text, title metaTitle or `{heading} – Smoke MKK`; then its page-builder
//   sections (R-F24) with the home components, look and section rule (one <h1>, sections <h2>).
// Any other path answers 404 (error.vue, notFound.*).
import type { PageContent } from '#shared/types/content'
import { fill, strings as S } from '~/utils/strings'

const route = useRoute()
const slug = String(route.params.slug ?? '')

const { data: page, error } = await useFetch<PageContent>(`/api/_content/page/${encodeURIComponent(slug)}`, {
  key: `page-${slug}`,
  retry: 0,
})
if (error.value || !page.value) {
  throw createError({ statusCode: error.value?.statusCode === 404 ? 404 : 502, fatal: true })
}

const form = computed(() => (page.value?.contentType === 'formPage' ? page.value : null))
const content = computed(() => (page.value?.contentType === 'contentPage' ? page.value : null))

// §5.10 R-F24: the sections as on home (index.vue): a wish block only while a category allows
// wishes (L5; categories read only when the page has one), the last section drops its rule.
// `?? []`: a cached page from before R-B37 has no `sections`.
const hasWish = (content.value?.sections ?? []).some((s) => s.type === 'homeWishSection')
const { data: categories } = hasWish ? await useContent('categories') : { data: ref(null) }
const sections = computed(() =>
  (content.value?.sections ?? []).filter(
    (s) => s.type !== 'homeWishSection' || (categories.value ?? []).some((c) => c.allowWish),
  ),
)

const isJobs = form.value?.formKind === 'application'
const { data: jobs } = isJobs ? await useContent('jobs') : { data: ref(null) }
const { data: settings } = await useContent('settings')
const contactEmail = computed(() => settings.value?.contactEmail ?? '')

// PM after R-F4: `{heading} – Smoke MKK` for title and og:title.
// §5.10: a contentPage's own metaTitle wins when the editor set one.
const title = computed(
  () => content.value?.metaTitle || fill(S['title.page'], { heading: page.value?.heading ?? '' }),
)
useSeoMeta({
  title,
  description: () => page.value?.metaDescription || undefined,
  ogTitle: title,
  ogDescription: () => page.value?.metaDescription || undefined,
})

// §5.10 "Share image": the page's own picture, absolute; without one app.vue's /logo.png stays.
const share = page.value.shareImage
if (share) {
  const image = useRequestURL().origin + share.url
  useSeoMeta({
    ogImage: image,
    ogImageWidth: share.width,
    ogImageHeight: share.height,
    twitterImage: image,
    twitterCard: 'summary_large_image',
  })
}

const link =
  'rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <div>
    <!-- Single root element: the layout's out-in page transition needs one (NUXT_E4004, R-FX2). -->
    <!-- §5.10 contentPage: LegalPage's width, heading and .rich-text type; then the sections at
         their own widths, as on home (the section's top padding is the gap, so no bottom padding). -->
    <article v-if="content">
      <div class="mx-auto max-w-3xl px-4 pt-16" :class="sections.length ? 'sm:px-6' : 'pb-16'">
        <h1 class="heading text-3xl hyphens-auto break-words text-balance sm:text-5xl">{{ content.heading }}</h1>
        <!-- Editor rich text (trusted, from the backoffice only). -->
        <div v-if="content.body" class="rich-text mt-6 text-lg leading-relaxed" v-html="content.body" />
      </div>
      <template v-for="(s, si) in sections" :key="s.type === 'homeTextSection' ? s.id : s.type">
        <TextSection v-if="s.type === 'homeTextSection'" :section="s" :rule="si < sections.length - 1" />
        <ProductWishes v-else :title="s.wishTitle" :lead="s.wishLead" :rule="si < sections.length - 1" />
      </template>
    </article>
    <article v-else-if="form" class="mx-auto max-w-3xl px-4 py-16">
      <h1 class="heading text-3xl hyphens-auto break-words text-balance sm:text-5xl">{{ form.heading }}</h1>
      <!-- Editor rich text (trusted, from the backoffice only), the legal pages' type (.rich-text). -->
      <div v-if="form.intro" class="rich-text mt-6 text-lg leading-relaxed" v-html="form.intro" />

      <template v-if="form.formKind === 'application'">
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
      <PartnerForm v-else-if="form.formKind === 'partner'" class="mt-10" />
      <WholesaleForm v-else-if="form.formKind === 'wholesale'" class="mt-10" />
      <ContactForm v-else class="mt-10" />
    </article>
  </div>
</template>
