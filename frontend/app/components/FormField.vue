<script setup lang="ts">
// One field of the R-F4 forms (docs/PLAN.md §9.1 R-F4, ui-ux-pro-max Forms & Feedback): the shared
// label / control / error pattern for all four forms.
// - Label always visible above the control (input-labels), `*` after it for required fields; the
//   control carries `required`, so screen readers say it too (the mark itself is aria-hidden).
// - Error text directly under the control, tied to it with aria-describedby + aria-invalid
//   (error-placement); FormShell moves focus to the first [aria-invalid="true"] after a submit.
// - Native controls only: input (text, email, tel, datetime-local), textarea, select, radio group
//   in a fieldset + legend (field-grouping). ≥ 48 px tall controls, radio rows ≥ 44 px
//   (touch-friendly-input); semantic types + autocomplete (input-type-keyboard, autofill-support).
// - Colours (main.css tokens): control edge Off White at 50 % (4.6:1 on the page background, 4.5:1
//   on the card: non-text ≥ 3:1), Pink when focused plus the global focus ring; error text and edge
//   --destructive-foreground (6.1:1 on the card), with an icon so the state is not colour alone.
import { strings } from '~/utils/strings'

interface Option {
  value: string
  label: string
}

const props = withDefaults(
  defineProps<{
    id: string
    label: string
    type?: 'text' | 'email' | 'tel' | 'datetime-local' | 'textarea' | 'select' | 'radio'
    error?: string | null
    required?: boolean
    autocomplete?: string
    inputmode?: 'text' | 'decimal' | 'email' | 'tel'
    options?: Option[]
    disabled?: boolean
  }>(),
  { type: 'text', error: null, required: false, autocomplete: undefined, inputmode: undefined, options: () => [], disabled: false },
)

const model = defineModel<string>({ required: true })
const errorId = computed(() => `${props.id}-error`)
const control = computed(() => [
  'block w-full rounded-2xl border-2 bg-background px-4 text-base text-foreground transition-colors duration-200 focus:border-primary disabled:cursor-not-allowed disabled:opacity-50',
  props.error ? 'border-destructive-foreground' : 'border-foreground/50 hover:border-foreground/70',
])
</script>

<template>
  <fieldset v-if="type === 'radio'" class="min-w-0" :aria-describedby="error ? errorId : undefined">
    <legend class="text-base font-bold">
      {{ label }}<span v-if="required" aria-hidden="true"> {{ strings['form.requiredMark'] }}</span>
    </legend>
    <div class="mt-1 flex flex-wrap gap-x-6">
      <label
        v-for="o in options"
        :key="o.value"
        :for="`${id}-${o.value}`"
        class="inline-flex min-h-11 cursor-pointer items-center gap-3 text-base"
      >
        <input
          :id="`${id}-${o.value}`"
          v-model="model"
          type="radio"
          :name="id"
          :value="o.value"
          :required="required"
          :aria-invalid="error ? 'true' : undefined"
          :aria-describedby="error ? errorId : undefined"
          class="size-5 shrink-0 cursor-pointer accent-primary"
        />
        {{ o.label }}
      </label>
    </div>
    <p v-if="error" :id="errorId" class="field-error">
      <svg class="mt-0.5 size-4 shrink-0" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true">
        <circle cx="12" cy="12" r="9" />
        <path d="M12 7.5v5.5M12 16.5v.01" />
      </svg>
      {{ error }}
    </p>
  </fieldset>

  <div v-else class="min-w-0">
    <label :for="id" class="block text-base font-bold">
      {{ label }}<span v-if="required" aria-hidden="true"> {{ strings['form.requiredMark'] }}</span>
    </label>
    <textarea
      v-if="type === 'textarea'"
      :id="id"
      v-model="model"
      :name="id"
      rows="5"
      :required="required"
      :autocomplete="autocomplete"
      :aria-invalid="error ? 'true' : undefined"
      :aria-describedby="error ? errorId : undefined"
      :class="[control, 'mt-1.5 min-h-32 resize-y py-3 leading-relaxed']"
    />
    <div v-else-if="type === 'select'" class="relative mt-1.5">
      <select
        :id="id"
        v-model="model"
        :name="id"
        :required="required"
        :disabled="disabled"
        :autocomplete="autocomplete"
        :aria-invalid="error ? 'true' : undefined"
        :aria-describedby="error ? errorId : undefined"
        :class="[control, 'min-h-12 cursor-pointer appearance-none py-2.5 pr-11']"
      >
        <!-- No choice yet: an empty-valued first option (§6 form.select.placeholder), so nothing is
             preselected by accident and `required` still fires. -->
        <option value="">{{ strings['form.select.placeholder'] }}</option>
        <option v-for="o in options" :key="o.value" :value="o.value">{{ o.label }}</option>
      </select>
      <svg
        class="pointer-events-none absolute top-1/2 right-4 size-5 -translate-y-1/2 text-foreground"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        stroke-width="1.5"
        stroke-linecap="round"
        stroke-linejoin="round"
        aria-hidden="true"
      >
        <path d="m6 9 6 6 6-6" />
      </svg>
    </div>
    <input
      v-else
      :id="id"
      v-model="model"
      :name="id"
      :type="type"
      :required="required"
      :autocomplete="autocomplete"
      :inputmode="inputmode"
      :aria-invalid="error ? 'true' : undefined"
      :aria-describedby="error ? errorId : undefined"
      :class="[control, 'mt-1.5 min-h-12 py-2.5']"
    />
    <p v-if="error" :id="errorId" class="field-error">
      <svg class="mt-0.5 size-4 shrink-0" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true">
        <circle cx="12" cy="12" r="9" />
        <path d="M12 7.5v5.5M12 16.5v.01" />
      </svg>
      {{ error }}
    </p>
  </div>
</template>

<style scoped>
@reference "../assets/main.css";

.field-error {
  @apply mt-1.5 flex items-start gap-1.5 text-sm font-semibold text-destructive-foreground;
}
</style>
