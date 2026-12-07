<script setup lang="ts">
import { nextTick, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { strings as S } from '~/utils/strings'

const FLAG = 'ageConfirmed'
// Legal pages stay reachable without confirming (CLAUDE.md §5.5, docs/PLAN.md §4.3 F10).
const OPEN_ROUTES = new Set(['impressum', 'datenschutz'])

// `enabled`: the settings node's ageGateEnabled (docs/PLAN.md §4.3 "Rebuild"); off = the dialog
// never opens and reports itself closed at once, so the smoke intro dissolves.
const { enabled = true } = defineProps<{ enabled?: boolean }>()

// "closed": the gate is settled and shut (confirmed, a legal page, "Ja", or switched off). The
// layout lets the smoke intro dissolve on it (docs/PLAN.md §4.3 "Smoke intro"). Repeats are harmless.
const emit = defineEmits<{ closed: [] }>()

const route = useRoute()
const router = useRouter()
const dialog = ref<HTMLDialogElement | null>(null)
const deniedText = ref<HTMLParagraphElement | null>(null)
const denied = ref(false)
// SSR renders the dialog closed; localStorage is read in onMounted only (§4.3 "Rebuild").
let confirmed = false
let ready = false // set in onMounted, after the first navigation has settled

function isConfirmed(): boolean {
  try {
    return localStorage.getItem(FLAG) === '1'
  } catch {
    return false
  }
}

// Single source of truth for open/closed. Also runs on `close`: Chrome lets a second Escape
// through even when `cancel` is prevented, so an unconfirmed close outside the legal pages reopens.
function sync() {
  const d = dialog.value
  if (!d || !ready) return
  const shouldOpen = enabled && !confirmed && !OPEN_ROUTES.has(String(route.name))
  if (shouldOpen && !d.open) d.showModal()
  else if (!shouldOpen && d.open) d.close()
  if (!d.open) emit('closed')
}

onMounted(async () => {
  confirmed = isConfirmed()
  await router.isReady()
  ready = true
  sync()
})

watch(() => [route.name, enabled], sync)

function yes() {
  confirmed = true
  try {
    localStorage.setItem(FLAG, '1')
  } catch {
    // storage blocked (private mode): the gate simply shows again next visit
  }
  sync()
}

async function no() {
  denied.value = true
  await nextTick()
  deniedText.value?.focus()
}

const legalLink =
  'inline-flex min-h-11 items-center rounded-full px-3 text-sm text-muted-foreground transition-colors duration-200 hover:text-foreground'
</script>

<template>
  <dialog
    ref="dialog"
    closedby="none"
    :aria-labelledby="denied ? 'age-denied' : 'age-title'"
    :aria-describedby="denied ? undefined : 'age-body'"
    class="age-gate m-auto w-[min(28rem,calc(100vw-2rem))] rounded-card border border-edge bg-card px-6 py-8 text-card-foreground shadow-[0_0_48px_var(--glow)] backdrop:bg-background/90 backdrop:backdrop-blur-sm sm:p-10"
    @cancel.prevent
    @close="sync"
  >
    <p
      v-if="denied"
      id="age-denied"
      ref="deniedText"
      tabindex="-1"
      class="text-center text-lg font-medium"
    >
      {{ S['age.denied'] }}
    </p>
    <template v-else>
      <img src="/logo.webp" alt="" width="80" height="80" class="mx-auto mb-5 size-20 rounded-xl" />
      <h2 id="age-title" class="heading text-center text-3xl">{{ S['age.title'] }}</h2>
      <p id="age-body" class="mt-3 text-center text-muted-foreground">
        {{ S['age.body'] }}
      </p>
      <div class="mt-6 flex flex-col gap-3">
        <button
          type="button"
          autofocus
          class="min-h-12 cursor-pointer rounded-full bg-primary px-6 py-2.5 text-[1.1875rem] font-extrabold text-primary-foreground transition duration-200 hover:brightness-110"
          @click="yes"
        >
          {{ S['age.yes'] }}
        </button>
        <button
          type="button"
          class="min-h-12 cursor-pointer rounded-full border border-secondary/60 px-6 py-2.5 text-[1.1875rem] font-extrabold transition-colors duration-200 hover:bg-muted"
          @click="no"
        >
          {{ S['age.no'] }}
        </button>
      </div>
    </template>
    <!-- Both states: the legal pages must stay reachable from the gate. Navigating there closes it
         (sync on route.name). -->
    <div class="mt-5 flex justify-center gap-2">
      <NuxtLink to="/impressum" :class="legalLink">{{ S['footer.imprint'] }}</NuxtLink>
      <NuxtLink to="/datenschutz" :class="legalLink">{{ S['footer.privacy'] }}</NuxtLink>
    </div>
  </dialog>
</template>
