<script setup lang="ts">
// K1 Standortpartner (docs/PLAN.md §5.4 PartnerForm, §6 R4 labels). siteTypeOther appears and is
// required only for siteType "other" (progressive disclosure). Pattern: FormShell + FormField.
import { computed, reactive } from 'vue'
import type { PartnerForm } from '~/utils/api'
import type { FieldRule } from '~/utils/forms'
import { strings as S } from '~/utils/strings'

const m = reactive({
  company: '',
  contactName: '',
  siteAddress: '',
  siteType: '',
  siteTypeOther: '',
  email: '',
  phone: '',
  message: '',
})

const SITE_TYPES = ['petrol', 'kiosk', 'gastro', 'leisure', 'office', 'other'] as const
const siteTypes = SITE_TYPES.map((v) => ({ value: v, label: S[`field.siteType.${v}`] }))

const rules = computed<FieldRule[]>(() => [
  { key: 'company', required: true, max: 100 },
  { key: 'contactName', required: true, max: 100 },
  { key: 'siteAddress', required: true, max: 200 },
  { key: 'siteType', required: true },
  ...(m.siteType === 'other' ? [{ key: 'siteTypeOther', required: true, max: 100 }] : []),
  { key: 'email', required: true, max: 254, kind: 'email' },
  { key: 'phone', max: 100 },
  { key: 'message', max: 2000 },
])

const body = (): PartnerForm => ({
  company: m.company.trim(),
  contactName: m.contactName.trim(),
  siteAddress: m.siteAddress.trim(),
  siteType: m.siteType as PartnerForm['siteType'],
  siteTypeOther: m.siteType === 'other' ? m.siteTypeOther.trim() : '',
  email: m.email.trim(),
  phone: m.phone.trim(),
  message: m.message.trim(),
})
</script>

<template>
  <FormShell v-slot="{ errors }" kind="partner" :rules="rules" :model="m" :body="body">
    <FormField
      id="partner-company"
      v-model="m.company"
      :label="S['field.company']"
      required
      autocomplete="organization"
      :error="errors.company"
    />
    <FormField
      id="partner-contactName"
      v-model="m.contactName"
      :label="S['field.contactName']"
      required
      autocomplete="name"
      :error="errors.contactName"
    />
    <FormField
      id="partner-siteAddress"
      v-model="m.siteAddress"
      :label="S['field.siteAddress']"
      required
      autocomplete="street-address"
      :error="errors.siteAddress"
    />
    <FormField
      id="partner-siteType"
      v-model="m.siteType"
      type="select"
      :options="siteTypes"
      :label="S['field.siteType']"
      required
      :error="errors.siteType"
    />
    <FormField
      v-if="m.siteType === 'other'"
      id="partner-siteTypeOther"
      v-model="m.siteTypeOther"
      :label="S['field.siteTypeOther']"
      required
      :error="errors.siteTypeOther"
    />
    <div class="grid gap-6 sm:grid-cols-2">
      <FormField
        id="partner-email"
        v-model="m.email"
        type="email"
        :label="S['field.email']"
        required
        autocomplete="email"
        :error="errors.email"
      />
      <FormField
        id="partner-phone"
        v-model="m.phone"
        type="tel"
        :label="S['field.phone']"
        autocomplete="tel"
        :error="errors.phone"
      />
    </div>
    <FormField
      id="partner-message"
      v-model="m.message"
      type="textarea"
      :label="S['field.message']"
      :error="errors.message"
    />
  </FormShell>
</template>
