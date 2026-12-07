<script setup lang="ts">
// K4 Bewerbung (docs/PLAN.md §5.4 ApplicationForm, §6 R4). The job select lists the active jobs the
// page shows above the form (one job: preselected). Email or phone, at least one (§6
// form.error.contact, shown under E-Mail). §6 form.application.notice above the button.
import { computed, reactive } from 'vue'
import type { ApplicationForm } from '~/utils/api'
import type { FieldRule } from '~/utils/forms'
import { strings as S } from '~/utils/strings'
import type { JobContent } from '#shared/types/content'

const props = defineProps<{ jobs: JobContent[] }>()

const m = reactive({
  jobId: props.jobs.length === 1 ? (props.jobs[0]?.id ?? '') : '',
  name: '',
  email: '',
  phone: '',
  message: '',
})
const jobOptions = computed(() => props.jobs.map((j) => ({ value: j.id, label: j.title })))

const rules = computed<FieldRule[]>(() => [
  { key: 'jobId', required: true },
  { key: 'name', required: true, max: 100 },
  { key: 'email', max: 254, kind: 'email' },
  { key: 'phone', max: 100 },
  { key: 'message', max: 2000 },
])
const extra = (): Record<string, string> =>
  !m.email.trim() && !m.phone.trim() ? { email: S['form.error.contact'] } : {}

const body = (): ApplicationForm => ({
  jobId: m.jobId,
  name: m.name.trim(),
  email: m.email.trim(),
  phone: m.phone.trim(),
  message: m.message.trim(),
})
</script>

<template>
  <FormShell
    v-slot="{ errors }"
    kind="application"
    :rules="rules"
    :model="m"
    :body="body"
    :extra="extra"
    :notice="S['form.application.notice']"
  >
    <FormField
      id="application-jobId"
      v-model="m.jobId"
      type="select"
      :options="jobOptions"
      :label="S['field.job']"
      required
      :error="errors.jobId"
    />
    <FormField
      id="application-name"
      v-model="m.name"
      :label="S['field.name']"
      required
      autocomplete="name"
      :error="errors.name"
    />
    <div class="grid gap-6 sm:grid-cols-2">
      <FormField
        id="application-email"
        v-model="m.email"
        type="email"
        :label="S['field.email']"
        autocomplete="email"
        :error="errors.email"
      />
      <FormField
        id="application-phone"
        v-model="m.phone"
        type="tel"
        :label="S['field.phone']"
        autocomplete="tel"
        :error="errors.phone"
      />
    </div>
    <FormField
      id="application-message"
      v-model="m.message"
      type="textarea"
      :label="S['field.message']"
      :error="errors.message"
    />
  </FormShell>
</template>
