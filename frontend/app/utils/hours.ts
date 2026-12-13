// §5.15 weekday opening hours: grouping for the table and the open-now check. Pure functions (no
// Vue, no window), so a node probe can check them; the caller passes `now` on the client only.
import type { OpeningHoursRow, Weekday } from './api'
import { fill, strings as S } from './strings'

export const WEEKDAYS: Weekday[] = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
const DAY_LABEL: Record<Weekday, string> = {
  Mon: S['hours.day.Mon'], Tue: S['hours.day.Tue'], Wed: S['hours.day.Wed'], Thu: S['hours.day.Thu'],
  Fri: S['hours.day.Fri'], Sat: S['hours.day.Sat'], Sun: S['hours.day.Sun'],
}

const minutes = (hhmm: string) => {
  const [h, m] = hhmm.split(':').map(Number)
  return (h ?? 0) * 60 + (m ?? 0)
}

export interface HoursLine { days: string; times: string | null }   // times null = closed

// One line per run of consecutive days with the same times (`Mo–Fr`, single `Sa`), in week order.
// A day in two rows (split shift) lists both ranges, earliest first. Closed runs: times null, the
// caller renders §6 hours.closed with the days.
export function groupHours(rows: OpeningHoursRow[]): HoursLine[] {
  const perDay = WEEKDAYS.map((d) => {
    const ranges = rows
      .filter((r) => r.days.includes(d))
      .sort((a, b) => minutes(a.from) - minutes(b.from))
      .map((r) => fill(S['hours.range'], { from: r.from, to: r.to }))
    return ranges.length ? ranges.join(', ') : null
  })
  const lines: HoursLine[] = []
  let start = 0
  for (let i = 1; i <= 7; i++) {
    if (i < 7 && perDay[i] === perDay[start]) continue
    const days = i - 1 === start
      ? DAY_LABEL[WEEKDAYS[start]!]
      : `${DAY_LABEL[WEEKDAYS[start]!]}–${DAY_LABEL[WEEKDAYS[i - 1]!]}`
    lines.push({ days, times: perDay[start] ?? null })
    start = i
  }
  return lines
}

const BERLIN = new Intl.DateTimeFormat('en-US', {
  timeZone: 'Europe/Berlin', weekday: 'short', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})

// Open at `now` in Europe/Berlin, whatever the visitor's zone. `to` ≤ `from` runs past midnight:
// the row's day from `from` on, and the next morning until `to` (00:00–00:00 = the whole day).
export function isOpenAt(rows: OpeningHoursRow[], now: Date): boolean {
  const parts = Object.fromEntries(BERLIN.formatToParts(now).map((p) => [p.type, p.value]))
  const today = WEEKDAYS.indexOf(parts.weekday as Weekday)
  const t = Number(parts.hour) * 60 + Number(parts.minute)
  const yesterday = WEEKDAYS[(today + 6) % 7]!
  return rows.some((r) => {
    const from = minutes(r.from)
    const to = minutes(r.to)
    if (to > from) return r.days.includes(WEEKDAYS[today]!) && t >= from && t < to
    return (r.days.includes(WEEKDAYS[today]!) && t >= from) || (r.days.includes(yesterday) && t < to)
  })
}
