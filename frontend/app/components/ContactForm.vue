<script setup lang="ts">
// K3 Kontakt (docs/PLAN.md §5.4 ContactForm, §6 R4). Topic first; for "fault" the fault block
// appears (progressive disclosure, grouped in a fieldset): Standort → Automat from
// GET /api/forms/fault-locations (every location and machine, unpublished ones included, K3), the
// machine select follows the location and is preselected when the location has one machine;
// datetime-local and the optional amount. The message label becomes "Was ist passiert?" then.
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { fetchFaultLocations, placeName, type ContactForm, type FaultLocation } from '~/utils/api'
import type { FieldRule } from '~/utils/forms'
import { fill, strings as S } from '~/utils/strings'

const m = reactive({
  topic: 'general', // the common case preselected; Störung opens the fault block
  name: '',
  email: '',
  phone: '',
  locationId: '',
  machineNumber: '',
  occurredAt: '',
  amountEuro: '',
  message: '',
})
const fault = computed(() => m.topic === 'fault')

const topics = [
  { value: 'general', label: S['field.topic.general'] },
  { value: 'fault', label: S['field.topic.fault'] },
  { value: 'other', label: S['field.topic.other'] },
]

// Loaded once in the browser when the form mounts (cached 60 s by the backend). A failure leaves the
// selects empty and says so under Standort (form.error.generic names the mail fallback).
const locations = ref<FaultLocation[]>([])
const locationsFailed = ref(false)
onMounted(async () => {
  try {
    locations.value = await fetchFaultLocations()
  } catch {
    locationsFailed.value = true
  }
})
const { data: settings } = useContent('settings')

const locationOptions = computed(() =>
  locations.value.map((l) => ({ value: String(l.id), label: placeName(l) })),
)
const machines = computed(() => locations.value.find((l) => String(l.id) === m.locationId)?.machines ?? [])
const machineOptions = computed(() =>
  machines.value.map((x) => ({
    value: String(x.number),
    label: fill(S['field.machineOption'], { number: x.number }) + (x.label ? ` ${x.label}` : ''),
  })),
)
// A new location resets the machine; a location with one machine selects it.
watch(
  () => m.locationId,
  () => {
    const only = machines.value.length === 1 ? machines.value[0] : undefined
    m.machineNumber = only ? String(only.number) : ''
  },
)

const rules = computed<FieldRule[]>(() => [
  { key: 'topic', required: true },
  { key: 'name', required: true, max: 100 },
  { key: 'email', required: true, max: 254, kind: 'email' },
  { key: 'phone', max: 100 },
  ...(fault.value
    ? [
        { key: 'locationId', required: true },
        { key: 'machineNumber', required: true },
        { key: 'occurredAt', required: true },
        { key: 'amountEuro', max: 10, kind: 'amount' as const },
      ]
    : []),
  { key: 'message', required: true, max: 2000 },
])

const body = (): ContactForm => ({
  topic: m.topic as ContactForm['topic'],
  name: m.name.trim(),
  email: m.email.trim(),
  phone: m.phone.trim(),
  message: m.message.trim(),
  locationId: fault.value && m.locationId ? Number(m.locationId) : null,
  machineNumber: fault.value && m.machineNumber ? Number(m.machineNumber) : null,
  occurredAt: fault.value && m.occurredAt ? m.occurredAt : null,
  amountEuro: fault.value ? m.amountEuro.trim() : '',
})
</script>

<template>
  <FormShell v-slot="{ errors }" kind="contact" :rules="rules" :model="m" :body="body">
    <FormField
      id="contact-topic"
      v-model="m.topic"
      type="radio"
      :options="topics"
      :label="S['field.topic']"
      required
      :error="errors.topic"
    />
    <FormField
      id="contact-name"
      v-model="m.name"
      :label="S['field.name']"
      required
      autocomplete="name"
      :error="errors.name"
    />
    <div class="grid gap-6 sm:grid-cols-2">
      <FormField
        id="contact-email"
        v-model="m.email"
        type="email"
        :label="S['field.email']"
        required
        autocomplete="email"
        :error="errors.email"
      />
      <FormField
        id="contact-phone"
        v-model="m.phone"
        type="tel"
        :label="S['field.phone']"
        autocomplete="tel"
        :error="errors.phone"
      />
    </div>

    <!-- Fault block: a fieldset with the topic's own words as its legend, set off by an edge. -->
    <fieldset v-if="fault" class="min-w-0 space-y-6 rounded-3xl border border-edge px-4 pt-2 pb-6 sm:px-6">
      <legend class="kicker px-2 text-sm text-secondary">{{ S['field.topic.fault'] }}</legend>
      <div>
        <FormField
          id="contact-locationId"
          v-model="m.locationId"
          type="select"
          :options="locationOptions"
          :label="S['field.location']"
          required
          :error="errors.locationId"
        />
        <p v-if="locationsFailed" class="mt-1.5 text-sm text-muted-foreground">
          {{ S['form.error.generic'].replace('{email}', settings?.contactEmail ?? '') }}
        </p>
      </div>
      <FormField
        id="contact-machineNumber"
        v-model="m.machineNumber"
        type="select"
        :options="machineOptions"
        :label="S['field.machine']"
        required
        :disabled="!m.locationId"
        :error="errors.machineNumber"
      />
      <div class="grid gap-6 sm:grid-cols-2">
        <FormField
          id="contact-occurredAt"
          v-model="m.occurredAt"
          type="datetime-local"
          :label="S['field.occurredAt']"
          required
          autocomplete="off"
          :error="errors.occurredAt"
        />
        <FormField
          id="contact-amountEuro"
          v-model="m.amountEuro"
          :label="S['field.amountEuro']"
          inputmode="decimal"
          autocomplete="transaction-amount"
          :error="errors.amountEuro"
        />
      </div>
    </fieldset>

    <FormField
      id="contact-message"
      v-model="m.message"
      type="textarea"
      :label="fault ? S['field.faultMessage'] : S['field.message']"
      required
      :error="errors.message"
    />
  </FormShell>
</template>
