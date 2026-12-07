<script setup lang="ts">
// K2 Großhandel (docs/PLAN.md §5.4 WholesaleForm, §6 R4). Firmenname appears and is required only
// for customerType "business"; `privat` drops it (progressive disclosure). §6 form.wholesale.notice
// above the button and in the success message. Pattern: FormShell + FormField.
import { computed, reactive } from 'vue'
import type { WholesaleForm } from '~/utils/api'
import type { FieldRule } from '~/utils/forms'
import { strings as S } from '~/utils/strings'

const m = reactive({ customerType: '', company: '', products: '', email: '', phone: '', message: '' })

const customerTypes = [
  { value: 'business', label: S['field.customerType.business'] },
  { value: 'private', label: S['field.customerType.private'] },
]

const rules = computed<FieldRule[]>(() => [
  { key: 'customerType', required: true },
  ...(m.customerType === 'business' ? [{ key: 'company', required: true, max: 100 }] : []),
  { key: 'products', required: true, max: 2000 },
  { key: 'email', required: true, max: 254, kind: 'email' },
  { key: 'phone', max: 100 },
  { key: 'message', max: 2000 },
])

const body = (): WholesaleForm => ({
  customerType: m.customerType as WholesaleForm['customerType'],
  company: m.customerType === 'business' ? m.company.trim() : '',
  products: m.products.trim(),
  email: m.email.trim(),
  phone: m.phone.trim(),
  message: m.message.trim(),
})
</script>

<template>
  <FormShell
    v-slot="{ errors }"
    kind="wholesale"
    :rules="rules"
    :model="m"
    :body="body"
    :notice="S['form.wholesale.notice']"
    notice-in-success
  >
    <FormField
      id="wholesale-customerType"
      v-model="m.customerType"
      type="radio"
      :options="customerTypes"
      :label="S['field.customerType']"
      required
      :error="errors.customerType"
    />
    <FormField
      v-if="m.customerType === 'business'"
      id="wholesale-company"
      v-model="m.company"
      :label="S['field.companyName']"
      required
      autocomplete="organization"
      :error="errors.company"
    />
    <FormField
      id="wholesale-products"
      v-model="m.products"
      type="textarea"
      :label="S['field.products']"
      required
      :error="errors.products"
    />
    <div class="grid gap-6 sm:grid-cols-2">
      <FormField
        id="wholesale-email"
        v-model="m.email"
        type="email"
        :label="S['field.email']"
        required
        autocomplete="email"
        :error="errors.email"
      />
      <FormField
        id="wholesale-phone"
        v-model="m.phone"
        type="tel"
        :label="S['field.phone']"
        autocomplete="tel"
        :error="errors.phone"
      />
    </div>
    <FormField
      id="wholesale-message"
      v-model="m.message"
      type="textarea"
      :label="S['field.message']"
      :error="errors.message"
    />
  </FormShell>
</template>
