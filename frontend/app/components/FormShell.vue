<script setup lang="ts">
// Everything the four R-F4 forms share (docs/PLAN.md §5.4, §6 R4): spam token, honeypot, client
// checks, the POST, server errors, success and failure states, the privacy line and the button.
// The form components only declare their fields (rules, model, body) and render them in the slot.
//
// ui-ux-pro-max Forms & Feedback: errors under the field (FormField) and focus to the first invalid
// field after a failed submit (focus-management, no summary); live re-check after the first try so
// a fixed field clears at once (inline-validation); loading text on the button, then success or a
// failure message in a role="alert" region (submit-feedback, aria-live-errors); the failure text
// carries a recovery path (error-recovery: retry later or mail). The success state replaces the
// form and takes focus on its heading.
import { nextTick, onMounted, ref, watch } from 'vue'
import { fetchFormToken, postForm, type FormBody, type FormKind } from '~/utils/api'
import { track } from '~/utils/analytics'
import { mapServerErrors, validate, type FieldRule } from '~/utils/forms'
import { splitAt, strings as S } from '~/utils/strings'

const props = defineProps<{
  kind: FormKind
  rules: FieldRule[] // the visible fields' rules (conditional fields only while shown)
  model: Record<string, string>
  body: () => Omit<FormBody, 'token' | 'website'>
  notice?: string // §6 form.wholesale.notice / form.application.notice: above the button (and in success for wholesale)
  noticeInSuccess?: boolean
  extra?: () => Record<string, string> // cross-field checks (K4: email or phone)
}>()

const { data: settings } = useContent('settings')
const contactEmail = computed(() => settings.value?.contactEmail ?? '')

const form = ref<HTMLFormElement | null>(null)
const successHeading = ref<HTMLElement | null>(null)
const errors = ref<Record<string, string>>({})
const failure = ref<'generic' | 'rate' | null>(null)
const sending = ref(false)
const sent = ref<{ email: string } | null>(null)
const tried = ref(false)
const website = ref('') // honeypot: stays "" for people

// K8 token: fetched when the form mounts (its 3 s minimum age has passed by the time a person
// submits), again after any failure (a used or expired one is not retried).
let token: string | null = null
async function loadToken() {
  try {
    token = (await fetchFormToken()).token
  } catch {
    token = null
  }
}
onMounted(loadToken)

const check = () => ({ ...validate(props.rules, props.model), ...(props.extra?.() ?? {}) })

// After a failed submit the shown errors follow the input: a corrected field clears at once and a
// message updates (required → email), but no new error appears on a field before the next submit
// (e.g. the fault fields revealed by switching the topic stay quiet until then).
watch(
  () => [props.model, props.rules],
  () => {
    if (!tried.value) return
    const now = check()
    errors.value = Object.fromEntries(Object.entries(now).filter(([k]) => k in errors.value))
  },
  { deep: true },
)

async function focusFirstInvalid() {
  await nextTick()
  form.value?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
}

async function submit() {
  if (sending.value) return
  tried.value = true
  failure.value = null
  errors.value = check()
  if (Object.keys(errors.value).length) return focusFirstInvalid()

  sending.value = true
  try {
    if (!token) await loadToken()
    if (!token) throw new Error('no token')
    const res = await postForm(props.kind, { ...props.body(), token, website: website.value } as FormBody)
    if (res.status === 204 || res.status === 200) {
      const email = (props.model.email ?? '').trim()
      sent.value = { email }
      // L4: one event, the form kind only, never a field value; a no-op without consent.
      track('form_submitted', { form: props.kind })
      await nextTick()
      successHeading.value?.focus()
      return
    }
    token = null
    const mapped = res.status === 400 && res.errors ? mapServerErrors(props.rules, props.model, res.errors) : null
    if (mapped) {
      errors.value = mapped
      void loadToken()
      return focusFirstInvalid()
    }
    failure.value = res.status === 429 ? 'rate' : 'generic'
  } catch {
    failure.value = 'generic'
  } finally {
    sending.value = false
  }
  void loadToken()
}

const privacy = splitAt(S['form.privacy'])
const generic = splitAt(S['form.error.generic'])
const link =
  'rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <div>
    <!-- Success replaces the form (§6 form.success.*); the heading takes focus so screen readers
         read the outcome and keyboard users continue from here (its scroll margin keeps the check
         icon clear of the sticky header). -->
    <div v-if="sent" class="rounded-card border border-edge bg-card px-6 py-10 text-center sm:px-10 sm:py-12">
      <svg
        class="mx-auto size-12 text-success"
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
      <h2 ref="successHeading" tabindex="-1" class="heading mt-4 scroll-mt-[calc(var(--header-h)+6rem)] text-3xl text-balance focus:outline-none sm:text-4xl">
        {{ S['form.success.title'] }}
      </h2>
      <p class="mt-4 text-lg leading-relaxed">{{ S['form.success.body'] }}</p>
      <p v-if="sent.email" class="mt-2 text-lg leading-relaxed break-words">
        {{ S['form.success.mail'].replace('{email}', sent.email) }}
      </p>
      <p v-if="notice && noticeInSuccess" class="mt-4 text-base text-muted-foreground">{{ notice }}</p>
    </div>

    <form
      v-else
      ref="form"
      novalidate
      :aria-busy="sending"
      class="rounded-card border border-edge bg-card px-5 py-8 min-[375px]:px-6 sm:px-10 sm:py-10"
      @submit.prevent="submit"
    >
      <div class="space-y-6">
        <slot :errors="errors" />
      </div>

      <!-- K8 honeypot (§6 form.honeypot): off screen, out of the accessibility tree and the tab
           order, no autofill; people never see it, naive bots fill it and the server drops the post. -->
      <div aria-hidden="true" class="absolute -left-[9999px] h-px w-px overflow-hidden">
        <label :for="`${kind}-website`">{{ S['form.honeypot'] }}</label>
        <input :id="`${kind}-website`" v-model="website" type="text" name="website" tabindex="-1" autocomplete="off" />
      </div>

      <p class="mt-8 text-sm leading-relaxed text-muted-foreground">
        {{ privacy.before }}<NuxtLink to="/datenschutz" :class="link">{{ privacy.inner }}</NuxtLink>{{ privacy.after }}
        {{ kind === 'application' ? S['form.retention.application'] : S['form.retention.default'] }}
      </p>
      <p v-if="notice" class="mt-3 text-base font-semibold">{{ notice }}</p>
      <p class="mt-3 text-sm text-muted-foreground">{{ S['form.required'] }}</p>

      <!-- Persistent live region: its text changes, the region itself is always there. -->
      <div role="alert" class="empty:hidden mt-4 text-base font-semibold text-destructive-foreground"
        ><template v-if="failure === 'rate'">{{ S['form.error.rate'] }}</template
        ><template v-else-if="failure === 'generic'"
          >{{ generic.before
          }}<a v-if="contactEmail" :href="`mailto:${contactEmail}`" :class="[link, 'text-foreground']">{{ contactEmail }}</a
          >{{ generic.after }}</template
        ></div
      >

      <!-- aria-disabled, not disabled, while sending: the button keeps focus. Dark purple on Pink
           4.4:1 at 19 px Extrabold (large text, as the age gate's button). -->
      <button
        type="submit"
        :aria-disabled="sending"
        class="mt-5 inline-flex min-h-12 w-full cursor-pointer items-center justify-center gap-2 rounded-full bg-primary px-8 py-2.5 text-[1.1875rem] font-extrabold text-primary-foreground transition duration-200 hover:brightness-110 aria-disabled:cursor-progress aria-disabled:opacity-70 sm:w-auto"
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
        {{ sending ? S['form.sending'] : S['form.submit'] }}
      </button>
    </form>
  </div>
</template>
