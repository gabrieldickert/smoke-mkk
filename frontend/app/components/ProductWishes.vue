<script setup lang="ts">
// §5.17 B12 (R-F16): the product-wish section of the home page — a one-field form that creates an
// unpublished wish, and the published wishes with a `Will ich auch` vote each. Since R-F17 (§5.6) it
// is the `homeWishSection` block: pages/index renders it at the block's position with the block's
// title and lead, and only while a category has L5 allowWish on. The list comes with the server HTML; a
// failed list read just shows no list (the form still works).
//
// ui-ux-pro-max Forms & Feedback: a visible label (input-labels), the error under the field tied
// with aria-describedby (error-placement), focus back to the field after a failed submit, loading
// text on the button, then the success line in a live region replacing the form (submit-feedback).
// Touch: input and buttons ≥ 44 px, 8 px+ gaps. The vote button keeps focus after the vote
// (aria-disabled, not disabled) and changes word and icon, not only colour (color-not-only).
import { nextTick, onMounted, ref } from 'vue'
import { fetchFormToken, fetchProductWishes, postProductWish, voteProductWish } from '~/utils/api'
import { track } from '~/utils/analytics'
import { fill, splitAt, strings as S } from '~/utils/strings'

const MAX = 100 // §5.17: name max 100 characters

// title/lead: the block's wishTitle/wishLead (empty lead = no paragraph). rule: the closing section
// rule as in the other sections; off when this is the page's last section (§5.6, R-F6).
withDefaults(defineProps<{ title: string; lead?: string; rule?: boolean }>(), { lead: '', rule: true })

const { data: wishes } = await useAsyncData('product-wishes', () => fetchProductWishes().catch(() => []))
const { data: settings } = useContent('settings')
const contactEmail = computed(() => settings.value?.contactEmail ?? '')

const name = ref('')
const website = ref('') // K8 honeypot: stays "" for people
const error = ref<string | null>(null)
const failure = ref<'generic' | 'rate' | null>(null)
const sending = ref(false)
const sent = ref(false)
const input = ref<HTMLInputElement | null>(null)
const successLine = ref<HTMLElement | null>(null)

// K8 token, as FormShell: fetched on mount (3 s minimum age), again after every failure.
let token: string | null = null
async function loadToken() {
  try {
    token = (await fetchFormToken()).token
  } catch {
    token = null
  }
}
onMounted(loadToken)

const check = (v: string) =>
  !v ? S['form.error.required'] : v.length > MAX ? fill(S['form.error.tooLong'], { max: MAX }) : null

async function submit() {
  if (sending.value) return
  failure.value = null
  const v = name.value.trim()
  error.value = check(v)
  if (error.value) return input.value?.focus()

  sending.value = true
  try {
    if (!token) await loadToken()
    if (!token) throw new Error('no token')
    const res = await postProductWish({ name: v, website: website.value, token })
    token = null
    if (res.status === 204 || res.status === 200) {
      sent.value = true
      track('form_submitted', { form: 'product_wish' }) // L4: a no-op without consent
      await nextTick()
      successLine.value?.focus()
      return
    }
    const code = res.status === 400 ? res.errors?.name?.[0] ?? res.errors?.Name?.[0] : undefined
    if (code === 'required' || code === 'tooLong') {
      error.value = code === 'required' ? S['form.error.required'] : fill(S['form.error.tooLong'], { max: MAX })
      input.value?.focus()
    } else failure.value = res.status === 429 ? 'rate' : 'generic'
  } catch {
    failure.value = 'generic'
  } finally {
    sending.value = false
  }
  void loadToken()
}

// Votes: 204 and 409 (this device voted before) both end as `Gemerkt`; 404 (unpublished meanwhile)
// drops the row; 429 and the rest show the form's §6 failure text under the list.
const voted = ref(new Set<string>())
const voting = ref<string | null>(null)
const voteFailure = ref<'generic' | 'rate' | null>(null)

async function vote(key: string) {
  if (voting.value || voted.value.has(key)) return
  voting.value = key
  voteFailure.value = null
  try {
    const status = await voteProductWish(key)
    if (status === 204 || status === 200 || status === 409) voted.value = new Set(voted.value).add(key)
    else if (status === 404) wishes.value = (wishes.value ?? []).filter((w) => w.key !== key)
    else voteFailure.value = status === 429 ? 'rate' : 'generic'
  } catch {
    voteFailure.value = 'generic'
  } finally {
    voting.value = null
  }
}

const generic = splitAt(S['form.error.generic'])
const link =
  'rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <section aria-labelledby="wish-title" class="pt-[clamp(4.5rem,7.8vw,7rem)]" :class="{ 'pb-16': !rule }">
    <Reveal class="mx-auto max-w-3xl px-4 sm:px-6">
      <h2 id="wish-title" class="heading text-center text-[clamp(2.5rem,6vw,4.5rem)] leading-none text-balance">
        {{ title }}
      </h2>
      <p
        v-if="lead"
        class="mx-auto mt-5 max-w-[40rem] text-center text-[clamp(1.125rem,1.6vw,1.375rem)] leading-snug font-bold whitespace-pre-line text-pretty"
      >
        {{ lead }}
      </p>

      <!-- The card: the form, or after a success its line (focusable, so it is read and keyboard
           users continue from here). Same card and control language as the R-F4 forms. -->
      <div class="mt-10 rounded-card border border-edge bg-card px-5 py-7 min-[375px]:px-6 sm:px-10 sm:py-9">
        <p
          v-if="sent"
          ref="successLine"
          tabindex="-1"
          role="status"
          class="flex items-center justify-center gap-3 text-center text-lg font-bold focus:outline-none"
        >
          <svg
            class="size-7 shrink-0 text-success"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            stroke-width="1.5"
            stroke-linecap="round"
            stroke-linejoin="round"
            aria-hidden="true"
          >
            <circle cx="12" cy="12" r="9.5" />
            <path d="m7.5 12.5 3 3 6-6.5" />
          </svg>
          {{ S['wish.success'] }}
        </p>
        <form v-else novalidate :aria-busy="sending" class="relative" @submit.prevent="submit">
          <label for="wish-name" class="block text-base font-bold">{{ S['wish.label'] }}</label>
          <div class="mt-2 flex flex-col gap-3 sm:flex-row sm:items-start">
            <div class="min-w-0 flex-1">
              <input
                id="wish-name"
                ref="input"
                v-model="name"
                type="text"
                name="name"
                required
                autocomplete="off"
                :maxlength="MAX"
                :aria-invalid="error ? 'true' : undefined"
                :aria-describedby="error ? 'wish-name-error' : undefined"
                :class="[
                  'block min-h-12 w-full rounded-2xl border-2 bg-background px-4 text-base text-foreground transition-colors duration-200 focus:border-primary',
                  error ? 'border-destructive-foreground' : 'border-foreground/50 hover:border-foreground/70',
                ]"
              />
              <p v-if="error" id="wish-name-error" class="mt-2 flex items-start gap-1.5 text-sm font-semibold text-destructive-foreground">
                <svg
                  class="mt-0.5 size-4 shrink-0"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  stroke-width="2"
                  stroke-linecap="round"
                  aria-hidden="true"
                >
                  <circle cx="12" cy="12" r="9" />
                  <path d="M12 7.5v5M12 16h.01" />
                </svg>
                {{ error }}
              </p>
            </div>
            <!-- aria-disabled while sending: the button keeps focus. Dark purple on Pink, 19 px
                 Extrabold (large text, 4.4:1), as the forms' submit button. -->
            <button
              type="submit"
              :aria-disabled="sending"
              class="inline-flex min-h-12 shrink-0 cursor-pointer items-center justify-center gap-2 rounded-full bg-primary px-8 py-2.5 text-[1.1875rem] font-extrabold text-primary-foreground transition duration-200 hover:brightness-110 aria-disabled:cursor-progress aria-disabled:opacity-70"
            >
              <svg
                v-if="sending"
                class="size-5 animate-spin motion-reduce:animate-none"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="2"
                stroke-linecap="round"
                aria-hidden="true"
              >
                <path d="M12 3a9 9 0 1 0 9 9" />
              </svg>
              {{ sending ? S['form.sending'] : S['wish.submit'] }}
            </button>
          </div>

          <!-- K8 honeypot, as in FormShell: off screen, out of the accessibility tree and tab order. -->
          <div aria-hidden="true" class="absolute -left-[9999px] h-px w-px overflow-hidden">
            <label for="wish-website">{{ S['form.honeypot'] }}</label>
            <input id="wish-website" v-model="website" type="text" name="website" tabindex="-1" autocomplete="off" />
          </div>

          <div role="alert" class="empty:hidden mt-4 text-base font-semibold text-destructive-foreground"
            ><template v-if="failure === 'rate'">{{ S['form.error.rate'] }}</template
            ><template v-else-if="failure === 'generic'"
              >{{ generic.before
              }}<a v-if="contactEmail" :href="`mailto:${contactEmail}`" :class="[link, 'text-foreground']">{{ contactEmail }}</a
              >{{ generic.after }}</template
            ></div
          >
        </form>
      </div>

      <!-- Published wishes, alphabetical from the API. One row each: the name (Off White, wraps)
           and an outlined pill; voted = Pink edge + faint wash + check icon + `Gemerkt`. -->
      <ul v-if="wishes?.length" aria-labelledby="wish-title" class="mt-6 divide-y divide-border/60 border-y border-border/60">
        <li v-for="w in wishes" :key="w.key" class="flex items-center justify-between gap-4 py-2.5">
          <span class="min-w-0 text-base font-bold break-words">{{ w.name }}</span>
          <button
            type="button"
            :aria-disabled="voted.has(w.key) || voting === w.key"
            :class="[
              'inline-flex min-h-11 shrink-0 cursor-pointer items-center gap-1.5 rounded-full border-2 px-4 text-sm font-bold text-foreground transition-colors duration-200 aria-disabled:cursor-default',
              voted.has(w.key) ? 'border-primary bg-primary/15' : 'border-foreground/40 hover:border-foreground/70',
            ]"
            @click="vote(w.key)"
          >
            <svg
              v-if="voted.has(w.key)"
              class="size-4 shrink-0 text-primary"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="2"
              stroke-linecap="round"
              stroke-linejoin="round"
              aria-hidden="true"
            >
              <path d="m5 12.5 4.5 4.5L19 7.5" />
            </svg>
            {{ voted.has(w.key) ? S['wish.voted'] : S['wish.vote'] }}
            <span class="sr-only">: {{ w.name }}</span>
          </button>
        </li>
      </ul>
      <div role="alert" class="empty:hidden mt-3 text-base font-semibold text-destructive-foreground"
        ><template v-if="voteFailure === 'rate'">{{ S['form.error.rate'] }}</template
        ><template v-else-if="voteFailure === 'generic'"
          >{{ generic.before
          }}<a v-if="contactEmail" :href="`mailto:${contactEmail}`" :class="[link, 'text-foreground']">{{ contactEmail }}</a
          >{{ generic.after }}</template
        ></div
      >
    </Reveal>
    <div v-if="rule" class="mx-auto max-w-[82rem] px-4 sm:px-6">
      <hr class="mt-[clamp(4.5rem,8.3vw,7.5rem)] border-0 border-t border-foreground" />
    </div>
  </section>
</template>
