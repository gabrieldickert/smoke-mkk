// Check for the §5.5 preview token (R-F5): sign/verify, the backend's shared vector, tampered, expired,
// wrong key, empty key, non-ASCII-digit exp.
// No test framework (docs/PLAN.md §10): plain node:assert. Node ≥ 22.18 strips the types of the
// imported .ts file itself. Run: node frontend/scripts/check-preview-token.mjs
import assert from 'node:assert/strict'
import { createHmac } from 'node:crypto'
import { signPreviewToken, verifyPreviewToken } from '../server/utils/preview.ts'

const key = 'check-key-not-a-real-one'
const now = 1_800_000_000
const exp = now + 3600
const token = signPreviewToken(exp, key)

// The exact §5.5 format, computed independently: "{exp}." + base64url(HMAC-SHA256(key, "smk-preview:{exp}")).
const sig = createHmac('sha256', key).update(`smk-preview:${exp}`).digest('base64').replace(/=+$/, '')
assert.equal(token, `${exp}.${sig.replaceAll('+', '-').replaceAll('/', '_')}`)

assert.equal(verifyPreviewToken(token, key, now), exp, 'valid token')

// Shared vector from the backend's R-B6 self-check: both sides must produce and accept the same bytes.
const shared = '1800000000.g8DptM-wXQpr39hNec2KCejIvN_0vg8W5kTxkp4Wsss'
assert.equal(signPreviewToken(1800000000, 'smk-check-key'), shared, 'shared vector: sign')
assert.equal(verifyPreviewToken(shared, 'smk-check-key', 1799999999), 1800000000, 'shared vector: verify')
assert.equal(verifyPreviewToken(shared, 'smk-check-key', 1800000000), null, 'shared vector: expired at exp')
assert.equal(verifyPreviewToken(token, key, exp), null, 'expired at exp')
assert.equal(verifyPreviewToken(token, key, exp + 1), null, 'expired after exp')
assert.equal(verifyPreviewToken(token, 'another-key', now), null, 'wrong key')
assert.equal(verifyPreviewToken(token, '', now), null, 'empty key never validates')
assert.throws(() => signPreviewToken(exp, ''), 'no token without a key')

const last = token.at(-1) === 'A' ? 'B' : 'A'
assert.equal(verifyPreviewToken(token.slice(0, -1) + last, key, now), null, 'tampered signature')
assert.equal(verifyPreviewToken(`${exp + 1}${token.slice(String(exp).length)}`, key, now), null, 'tampered exp')
// exp is ASCII digits only, and signed as received: a leading zero changes the message.
assert.equal(verifyPreviewToken(`0${token}`, key, now), null, 'leading zero is another exp string')
for (const bad of ['', 'off', String(exp), `+${token}`, `-${token}`, `١${token}`, `${exp}.`, `.${sig}`, `${token}=`, `${token}x`, ` ${token}`]) {
  assert.equal(verifyPreviewToken(bad, key, now), null, `malformed: ${JSON.stringify(bad)}`)
}

console.log('preview token: all checks passed')
