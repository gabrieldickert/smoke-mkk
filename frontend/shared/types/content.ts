// Page texts as the content route returns them (server/api/_content, docs/PLAN.md §5.1): the
// mapped subset of the Umbraco Delivery API properties the site renders.

export interface MachineSlide {
  color: string // bunt | gruen | pink | blau | gelb
  title: string
  lead: string
}

export interface HomeContent {
  metaTitle: string
  metaDescription: string
  heroKicker: string
  heroLogoAlt: string
  sliderLead: string
  sliderTail: string
  sliderWords: string[]
  heroLead: string
  heroCta: string
  uspTitle: string
  uspLead: string
  uspItems: string[]
  insideTitle: string
  insideLead: string
  machineSlides: MachineSlide[]
  locationsTitle: string
  locationsKicker: string
  locationsLead: string
}

export interface SettingsContent {
  instagramUrl: string
  contactEmail: string
  footerClaim: string
  gaMeasurementId: string
  ageGateEnabled: boolean
}

export interface LegalContent {
  heading: string
  body: string // rich text markup from the backoffice (trusted editors), rendered with v-html
}

// §5.3 A3 banner (R-F3): the first published `banner` node by sort order. `text` is mandatory in
// the backoffice, so text "" means no banner is published now (the strip is not rendered).
export interface BannerContent {
  text: string
  link: { href: string; newTab: boolean } | null // Multi URL Picker, max 1
  image: { url: string; width: number; height: number } | null // Media Picker, single image
}
