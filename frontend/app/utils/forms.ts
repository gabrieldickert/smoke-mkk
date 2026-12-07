// The §5.4 field rules on the client (R-F4): the same required / max-length / email / amount checks
// the backend runs, so most mistakes are caught before a request, and the §6 form.error.* text for
// each. The server stays the authority: its `errors` are mapped onto the same fields (mapServerErrors).
import { fill, strings as S } from './strings'

export interface FieldRule {
  key: string // the §5.4 body field (camelCase), also the server's `errors` key
  required?: boolean
  max?: number
  kind?: 'email' | 'amount'
}

// Syntax only (the backend checks with MailAddress and refuses CR/LF): something@something.tld.
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/
// §5.4 amountEuro ("2,50"): the backend's rule — digits, optionally , or . and one or two decimals
// (≤ 10 characters via `max`).
const AMOUNT = /^\d+([.,]\d{1,2})?$/

export function checkField(rule: FieldRule, value: string): string | null {
  const v = value.trim()
  if (!v) return rule.required ? S['form.error.required'] : null
  if (rule.max && v.length > rule.max) return fill(S['form.error.tooLong'], { max: rule.max })
  if (rule.kind === 'email' && !EMAIL.test(v)) return S['form.error.email']
  if (rule.kind === 'amount' && !AMOUNT.test(v)) return S['form.error.amount']
  return null
}

export function validate(rules: FieldRule[], model: Record<string, string>): Record<string, string> {
  const errors: Record<string, string> = {}
  for (const rule of rules) {
    const e = checkField(rule, model[rule.key] ?? '')
    if (e) errors[rule.key] = e
  }
  return errors
}

// Server `errors` (ValidationProblemDetails, keyed by field) → §6 text per field. R-B4 sends a
// one-element array with a code per field: required · email · contact · tooLong · amount · invalid
// (a choice, location, machine, job or date the server does not know → form.error.invalid). The
// server's words are never shown; an unknown code falls back to the client check, else
// form.error.invalid. null when no key belongs to a field on this form (→ form.error.generic).
export function mapServerErrors(
  rules: FieldRule[],
  model: Record<string, string>,
  errors: Record<string, string[]>,
): Record<string, string> | null {
  const out: Record<string, string> = {}
  for (const [raw, codes] of Object.entries(errors)) {
    const key = raw.replace(/^\$\./, '').replace(/^./, (c) => c.toLowerCase())
    const rule = rules.find((r) => r.key === key)
    if (!rule) continue
    const code = Array.isArray(codes) ? codes[0] : String(codes)
    out[key] =
      code === 'required'
        ? S['form.error.required']
        : code === 'email'
          ? S['form.error.email']
          : code === 'contact'
            ? S['form.error.contact']
            : code === 'amount'
              ? S['form.error.amount']
              : code === 'tooLong'
                ? fill(S['form.error.tooLong'], { max: rule.max ?? 2000 })
                : code === 'invalid'
                  ? S['form.error.invalid']
                  : (checkField(rule, model[key] ?? '') ?? S['form.error.invalid'])
  }
  return Object.keys(out).length ? out : null
}
