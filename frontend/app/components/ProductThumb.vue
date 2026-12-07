<script setup lang="ts">
import { ref, watch } from 'vue'
import type { Category } from '~/utils/api'

// Product thumbnail (B8, §5.3, R-F3): the server-built 400×400 WebP crop, or the category pictogram
// when there is none or it fails to load. A fixed square box either way (48 px in the stock list,
// 32 px in search rows), so nothing shifts when the image arrives or fails (ui-ux-pro-max "Content
// Jumping": reserve media space; "Lazy Loading"). §6 R3: the image's alt is the product name; the
// pictogram is decorative (aria-hidden). Pictograms: six fixed fine-line icons per category key
// (PM decision §5.3; CI icon rule §4.3: stroke 1.5, no fill), quiet Off White at 65 % on the box.
const props = defineProps<{ src: string | null; alt: string; category: Category; small?: boolean }>()

const failed = ref(false)
watch(
  () => props.src,
  () => (failed.value = false),
)

const ICON: Record<Category, string[]> = {
  // pod vape: body, mouthpiece, window, button
  Vape: [
    'M8.5 9.5A1.5 1.5 0 0 1 10 8h4a1.5 1.5 0 0 1 1.5 1.5v10A1.5 1.5 0 0 1 14 21h-4a1.5 1.5 0 0 1-1.5-1.5z',
    'M10.5 8V4.5a1.5 1.5 0 0 1 3 0V8',
    'M8.5 12.5h7',
    'M12 16.5V18',
  ],
  // cigarette with filter line and a wisp
  Tobacco: ['M2.5 13.5h15v3h-15z', 'M13 13.5v3', 'M20 11c0-1.6-1.5-2-1.5-3.6S20 5.6 20 4'],
  // lighter: body, head, flame
  Accessory: [
    'M7.5 11.5A1.5 1.5 0 0 1 9 10h6a1.5 1.5 0 0 1 1.5 1.5v8A1.5 1.5 0 0 1 15 21H9a1.5 1.5 0 0 1-1.5-1.5z',
    'M9 10V7.5h4.5l1.5 2.5',
    'M11.25 2.5c1.2 1 1.75 1.9 1.75 2.75a1.75 1.75 0 0 1-3.5 0c0-.85.55-1.75 1.75-2.75z',
  ],
  // can: body, lid, label band
  Drink: [
    'M7 5.5v13c0 1.1 2.2 2 5 2s5-.9 5-2v-13',
    'M7 5.5c0 1.1 2.2 2 5 2s5-.9 5-2-2.2-2-5-2-5 .9-5 2z',
    'M7 10.5c0 1.1 2.2 2 5 2s5-.9 5-2',
  ],
  // crisp bag: crimped top, body, one crisp
  Snack: [
    'M6 5.5 7.5 4 9 5.5 10.5 4 12 5.5 13.5 4 15 5.5 16.5 4 18 5.5',
    'M6 5.5c.8 5 .8 10 0 15h12c-.8-5-.8-10 0-15',
    'M10 13.5c1-1.5 3-1.5 4 0-1 1.5-3 1.5-4 0z',
  ],
  // parcel
  Other: ['M12 3l8 4.5v9L12 21l-8-4.5v-9z', 'M4 7.5l8 4.5 8-4.5', 'M12 12v9'],
}
</script>

<template>
  <span
    :class="[
      'grid shrink-0 place-items-center overflow-hidden border border-edge bg-card text-muted-foreground',
      small ? 'size-8 rounded-lg' : 'size-12 rounded-xl',
    ]"
  >
    <img
      v-if="src && !failed"
      :src="src"
      :alt="alt"
      width="400"
      height="400"
      loading="lazy"
      decoding="async"
      class="size-full bg-foreground object-cover"
      @error="failed = true"
    />
    <svg
      v-else
      :class="small ? 'size-5' : 'size-7'"
      width="24"
      height="24"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.5"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path v-for="d in ICON[category] ?? ICON.Other" :key="d" :d="d" />
    </svg>
  </span>
</template>
