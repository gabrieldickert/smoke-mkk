<script setup lang="ts">
// Default share image for every page (§5.10 "Share image"): crawlers want an absolute og:image, so it
// is built from the request's origin (Host header, which Caddy passes on; https via X-Forwarded-Proto).
// [slug].vue overrides it with the page's own share image.
const origin = useRequestURL().origin
useSeoMeta({ ogImage: `${origin}/logo.png`, twitterCard: 'summary' })
</script>

<template>
  <NuxtLayout>
    <NuxtPage />
  </NuxtLayout>
</template>
