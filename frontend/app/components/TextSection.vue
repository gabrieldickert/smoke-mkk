<script setup lang="ts">
// §5.6 R-F17 part 2: the free section ("Freier Abschnitt"), repeatable, rendered at its block's
// position. The site's section rhythm (top padding, closing rule at 82rem) as the other sections.
// ui-ux-pro-max: long rich text reads left-aligned at ≈ 65–75 characters (Line Length), not
// centred; the image beside the text from md up and below it on phones (mobile-first, no
// horizontal scroll, images max-width 100 %, lazy below the fold); kicker Pink only at ≥ 19 px
// Extrabold and the button text ≥ 19 px Extrabold on Pink (both large-text contrast, §4.3);
// button ≥ 48 px tall (touch target).
// ponytail: §5.6 gives the image no width/height, so its box is not reserved before it loads (small
// layout shift below the fold). Upgrade path: width/height in the §5.6 shape, as on the banner.
import type { TextSection } from '#shared/types/content'

withDefaults(defineProps<{ section: TextSection; rule?: boolean }>(), { rule: true })
</script>

<template>
  <section
    :aria-labelledby="`text-${section.id}`"
    class="pt-[clamp(4.5rem,7.8vw,7rem)]"
    :class="{ 'pb-16': !rule }"
  >
    <Reveal
      class="mx-auto grid gap-10 px-4 sm:px-6 md:items-center"
      :class="section.image ? 'max-w-6xl md:grid-cols-2 md:gap-14' : 'max-w-3xl'"
    >
      <div class="min-w-0">
        <p
          v-if="section.kicker"
          class="kicker text-[clamp(1.1875rem,1.8vw,1.625rem)] leading-snug text-balance text-primary"
        >
          {{ section.kicker }}
        </p>
        <h2
          :id="`text-${section.id}`"
          class="heading text-[clamp(2.5rem,6vw,4.5rem)] leading-none text-balance"
          :class="{ 'mt-4': section.kicker }"
        >
          {{ section.title }}
        </h2>
        <!-- Editor rich text (trusted, from the backoffice only), the content pages' .rich-text. -->
        <div v-if="section.bodyHtml" class="rich-text mt-6 text-lg leading-relaxed" v-html="section.bodyHtml" />
        <a
          v-if="section.link"
          :href="section.link.href"
          :target="section.link.newTab ? '_blank' : undefined"
          :rel="section.link.newTab ? 'noopener' : undefined"
          class="mt-8 inline-flex min-h-12 items-center justify-center rounded-full bg-primary px-8 py-2.5 text-[1.1875rem] font-extrabold text-primary-foreground transition duration-200 hover:brightness-110"
        >
          {{ section.link.title }}
        </a>
      </div>
      <img
        v-if="section.image"
        :src="section.image.url"
        :alt="section.image.alt"
        loading="lazy"
        decoding="async"
        class="mx-auto h-auto max-h-[36rem] w-auto max-w-full rounded-card"
      />
    </Reveal>
    <div v-if="rule" class="mx-auto max-w-[82rem] px-4 sm:px-6">
      <hr class="mt-[clamp(4.5rem,8.3vw,7.5rem)] border-0 border-t border-foreground" />
    </div>
  </section>
</template>
