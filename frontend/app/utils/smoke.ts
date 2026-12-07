// Shared smoke texture (docs/PLAN.md §4.3 "Smoke intro", "Scroll smoke and smoking dividers"):
// the one texture generator in the tree. One tileable fBm noise field, freshly seeded on every page
// load, shapes SPRITES round puff sprites (grey from --foreground with patches of --logo-purple)
// for the intro and the scroll-smoke canvases. Drawn at 1:1 aspect (uniform
// scale only, §4.3), built on first use and cached for the page's lifetime. (The divider rims'
// tiles and reach mask went with the dividers in F36.)

export const SPRITE_PX = 256
export const SPRITES = 6
const FIELD = 256 // tileable fBm field, sampled by every sprite and tile
const SEED = (Math.random() * 0x7fffffff) | 0 // fresh noise per load (§4.3 "Randomness")
const OFFSET = Math.random() * FIELD // where in the field sprite 0 starts
export const rand = (a: number, b: number) => a + Math.random() * (b - a)

// --- noise ---------------------------------------------------------------------------------------
function hash(x: number, y: number, seed: number): number {
  let h = Math.imul(x, 374761393) + Math.imul(y, 668265263) + Math.imul(seed, 1442695041)
  h = Math.imul(h ^ (h >>> 13), 1274126177)
  return ((h ^ (h >>> 16)) >>> 0) / 4294967295
}

// Tileable fBm: 5 octaves of value noise, each on a periodic `cells` × `cells` lattice (4 … 64
// cells across the field), smoothstep-interpolated.
function buildField(): Float32Array {
  const f = new Float32Array(FIELD * FIELD)
  let amp = 0.5
  for (let o = 0, cells = 4; o < 5; o++, cells *= 2, amp *= 0.5) {
    const lat = new Float32Array(cells * cells)
    for (let j = 0; j < lat.length; j++) lat[j] = hash(j % cells, Math.floor(j / cells), SEED + o)
    const step = FIELD / cells
    for (let y = 0; y < FIELD; y++) {
      const y0 = Math.floor(y / step)
      const v = y / step - y0
      const sv = v * v * (3 - 2 * v)
      const r0 = y0 * cells
      const r1 = ((y0 + 1) % cells) * cells
      for (let x = 0; x < FIELD; x++) {
        const x0 = Math.floor(x / step)
        const u = x / step - x0
        const su = u * u * (3 - 2 * u)
        const x1 = (x0 + 1) % cells
        const a = lat[r0 + x0]!
        const b = lat[r0 + x1]!
        const c = lat[r1 + x0]!
        const d = lat[r1 + x1]!
        f[y * FIELD + x]! += amp * (a + (b - a) * su + (c - a) * sv + (a - b - c + d) * su * sv)
      }
    }
  }
  for (let j = 0; j < f.length; j++) f[j]! /= 0.97
  return f
}

// Bilinear sample with wrap-around; (u, v) in field pixels, >= -WRAP_PAD. FIELD is a power of two,
// so wrapping is a bit mask; the pad keeps `| 0` (truncation) equal to floor.
const WRAP_PAD = FIELD * 8
const MASK = FIELD - 1
function sample(f: Float32Array, u: number, v: number): number {
  u += WRAP_PAD
  v += WRAP_PAD
  const x = u | 0
  const y = v | 0
  const fx = u - x
  const fy = v - y
  const x0 = x & MASK
  const y0 = (y & MASK) * FIELD
  const x1 = (x0 + 1) & MASK
  const y1 = ((y + 1) & MASK) * FIELD
  const a = f[y0 + x0]!
  const b = f[y0 + x1]!
  const c = f[y1 + x0]!
  const d = f[y1 + x1]!
  return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy
}

export const clamp01 = (x: number) => (x < 0 ? 0 : x > 1 ? 1 : x)

type Rgb = [number, number, number]

// One puff: domain-warped noise inside a radial falloff whose edge is itself pushed around by the
// noise, so the silhouette is ragged and the inside streaky rather than a soft disc.
function renderSprite(f: Float32Array, i: number, smoke: Rgb, tint: Rgb): HTMLCanvasElement {
  const c = document.createElement('canvas')
  c.width = c.height = SPRITE_PX
  const ctx = c.getContext('2d')!
  const img = ctx.createImageData(SPRITE_PX, SPRITE_PX)
  const px = img.data
  const ox = OFFSET + i * 97.3
  const oy = OFFSET + i * 53.1
  const half = SPRITE_PX / 2
  for (let y = 0; y < SPRITE_PX; y++) {
    for (let x = 0; x < SPRITE_PX; x++) {
      const nx = (x - half) / half
      const ny = (y - half) / half
      const wx = sample(f, x * 0.55 + ox, y * 0.55 + oy) - 0.5
      const r = Math.sqrt(nx * nx + ny * ny) + wx * 0.9
      if (r >= 1) continue // outside the ragged edge: stays transparent (ImageData starts at 0)
      const fall = Math.pow((1 - r) / 0.75 > 1 ? 1 : (1 - r) / 0.75, 1.4)
      const wy = sample(f, x * 0.55 + oy + 131, y * 0.55 + ox + 71) - 0.5
      // billows: warped fBm; filaments: ridges (|n - 0.5| near 0) of a finer, harder-warped sample
      const dens = sample(f, x * 0.9 + wx * 140 + ox, y * 0.9 + wy * 140 + oy)
      const billow = clamp01((dens - 0.4) * 2.6)
      const ridge = 1 - Math.abs(sample(f, x * 1.6 + wy * 260 + oy, y * 1.6 + wx * 260 + ox) - 0.5) * 2
      const r2 = ridge * ridge
      const fil = r2 * r2 * r2
      let a = fall * clamp01(0.08 + 0.8 * billow * billow + 0.45 * fil * (0.4 + billow))
      a *= clamp01((1 - Math.hypot(nx, ny)) / 0.2) // the warped edge left up to 16 % alpha on the square border: a straight line
      const t = clamp01((sample(f, x * 0.3 + oy, y * 0.3 + ox) - 0.45) * 2.5) * 0.45
      const k = (y * SPRITE_PX + x) * 4
      px[k] = smoke[0] + (tint[0] - smoke[0]) * t
      px[k + 1] = smoke[1] + (tint[1] - smoke[1]) * t
      px[k + 2] = smoke[2] + (tint[2] - smoke[2]) * t
      px[k + 3] = a * 255
    }
  }
  ctx.putImageData(img, 0, 0)
  return c
}

// Token string (#hex, rgb(), oklch() …) → RGB, via the canvas colour parser on a 1 px scratch canvas.
function tokenRgb(name: string): Rgb {
  const c = document.createElement('canvas')
  c.width = c.height = 1
  const ctx = c.getContext('2d', { willReadFrequently: true })
  if (!ctx) return [200, 200, 210]
  ctx.fillStyle = getComputedStyle(document.documentElement).getPropertyValue(name).trim() || '#888'
  ctx.clearRect(0, 0, 1, 1)
  ctx.fillRect(0, 0, 1, 1)
  const d = ctx.getImageData(0, 0, 1, 1).data
  return [d[0]!, d[1]!, d[2]!]
}

let field: Float32Array | null = null
let sprites: HTMLCanvasElement[] | null = null

const noise = () => (field ??= buildField())

// Built on the first call (~50 ms on a desktop, one-off), then cached.
export function smokeSprites(): HTMLCanvasElement[] {
  if (!sprites) {
    const smoke = tokenRgb('--foreground')
    const tint = tokenRgb('--logo-purple') // F34: the CI's Purple, the old violet's successor
    sprites = Array.from({ length: SPRITES }, (_, i) => renderSprite(noise(), i, smoke, tint))
  }
  return sprites
}
