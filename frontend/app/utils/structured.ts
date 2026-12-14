// §5.17 L5 inMetadata (R-F16): the home page's one JSON-LD block (schema.org @graph) — the
// Organization and one Store per published location, each with the display names of the categories
// whose inMetadata switch is on. Product names never appear here (Tabakerzeugnisgesetz, §6 copy rules).
// Built during SSR from data the page already has (locations, settings) plus the category switches.
import type { Location, OpeningHoursRow, Weekday } from './api'

const DAY: Record<Weekday, string> = {
  Mon: 'Monday',
  Tue: 'Tuesday',
  Wed: 'Wednesday',
  Thu: 'Thursday',
  Fri: 'Friday',
  Sat: 'Saturday',
  Sun: 'Sunday',
}
const ALL_DAYS = Object.values(DAY).map((d) => `https://schema.org/${d}`)

// §5.15 rows as they are (a `closes` before `opens` means past midnight, which schema.org reads
// the same way). No rows: `24/7` (Mo-Su 00:00-23:59) when the access is 24/7 or unset — the
// machines' default — and nothing when the editor chose opening hours or "Sonstiges" without rows,
// so the metadata never claims round-the-clock access for an indoor site.
function hours(rows: OpeningHoursRow[] | null, access: Location['access']) {
  if (rows?.length)
    return rows.map((r) => ({
      '@type': 'OpeningHoursSpecification',
      dayOfWeek: r.days.map((d) => `https://schema.org/${DAY[d]}`),
      opens: r.from,
      closes: r.to,
    }))
  if (access && access.kind !== 'Always') return undefined
  return [{ '@type': 'OpeningHoursSpecification', dayOfWeek: ALL_DAYS, opens: '00:00', closes: '23:59' }]
}

export function structuredData(
  origin: string,
  locations: Location[],
  categoryNames: string[],
  socialUrls: string[],
): string {
  // R-F23: every non-empty https social URL (Instagram, TikTok).
  const sameAs = socialUrls.filter((u) => /^https:\/\//.test(u))
  const org = `${origin}/#organization`
  const catalog = categoryNames.length
    ? {
        '@type': 'OfferCatalog',
        itemListElement: categoryNames.map((name) => ({ '@type': 'OfferCatalog', name })),
      }
    : undefined
  const graph = [
    {
      '@type': 'Organization',
      '@id': org,
      name: 'Smoke MKK',
      url: `${origin}/`,
      logo: `${origin}/logo.png`,
      ...(sameAs.length ? { sameAs } : {}),
    },
    ...locations.map((l) => ({
      '@type': 'Store',
      '@id': `${origin}/?location=${encodeURIComponent(l.slug)}`,
      name: l.name,
      url: `${origin}/?location=${encodeURIComponent(l.slug)}`,
      ...(l.photoUrl?.startsWith('/') ? { image: `${origin}${l.photoUrl}` } : {}),
      parentOrganization: { '@id': org },
      address: {
        '@type': 'PostalAddress',
        streetAddress: l.street,
        postalCode: l.postalCode,
        addressLocality: l.city,
        addressCountry: 'DE',
      },
      geo: { '@type': 'GeoCoordinates', latitude: l.lat, longitude: l.lng },
      openingHoursSpecification: hours(l.openingHours, l.access),
      hasOfferCatalog: catalog,
    })),
  ]
  // `<` as <: no editor text can close the <script> element (`</script>`) or open a comment;
  // the JSON value is unchanged. undefined members drop out in stringify.
  return JSON.stringify({ '@context': 'https://schema.org', '@graph': graph }).replace(/</g, '\\u003c')
}
