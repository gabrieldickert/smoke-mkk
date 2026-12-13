// Page texts as the content route returns them (server/api/_content, docs/PLAN.md §5.1): the
// mapped subset of the Umbraco Delivery API properties the site renders.

export interface MachineSlide {
  color: string // bunt | gruen | pink | blau | gelb
  title: string
  lead: string
}

// §5.6 (R-F6): the home page's sections, one element type each, `type` = the element type alias.
// The content route sends only the blocks that render: in editor order, active ones only, the
// first of each type.
export interface HeroSection {
  type: 'homeHeroSection'
  heroKicker: string
  heroLogoAlt: string
}
export interface SliderSection {
  type: 'homeSliderSection'
  sliderLead: string
  sliderWords: string[]
  sliderTail: string
  heroLead: string
  heroCta: string
}
export interface UspSection {
  type: 'homeUspSection'
  uspTitle: string
  uspLead: string
  uspItems: string[]
}
export interface MachinesSection {
  type: 'homeMachinesSection'
  insideTitle: string
  insideLead: string
  machineSlides: MachineSlide[]
}
export interface LocationsSection {
  type: 'homeLocationsSection'
  locationsTitle: string
  locationsKicker: string
  locationsLead: string
}
export type HomeSection = HeroSection | SliderSection | UspSection | MachinesSection | LocationsSection

export interface HomeContent {
  metaTitle: string
  metaDescription: string
  sections: HomeSection[]
}

// §5.10 (R-F8): one editor link of the header/footer menu (settings, Multi URL Picker). href is a
// site path without trailing slash (`/faq`) or an http(s)/mailto URL; newTab = target `_blank`.
export interface NavLink {
  title: string
  href: string
  newTab: boolean
}

export interface SettingsContent {
  instagramUrl: string
  contactEmail: string
  footerClaim: string
  gaMeasurementId: string
  ageGateEnabled: boolean
  headerLinks: NavLink[] // pages with showIn Header, tree order, first 3; between Standorte and Kontakt
  footerLinks: NavLink[] // pages with showIn Footer, tree order; after Impressum/Datenschutz
  // §5.11 (R-F12): public variables (validated NAME -> value, GA_ID added) and the editor's script,
  // both run only after consent (analytics.ts). "" / {} = nothing to inject.
  scriptVars: Record<string, string>
  customScript: string
}

export interface LegalContent {
  heading: string
  body: string // rich text markup from the backoffice (trusted editors), rendered with v-html
}

// A single-image Media Picker item: site-relative `/media/...` URL (proxied to Umbraco), pixel size.
export interface MediaImage {
  url: string
  width: number
  height: number
}

// §5.3 A3 banner (R-F3): the first published `banner` node by sort order. `text` is mandatory in
// the backoffice, so text "" means no banner is published now (the strip is not rendered).
export interface BannerContent {
  text: string
  link: { href: string; newTab: boolean } | null // Multi URL Picker, max 1
  image: MediaImage | null // Media Picker, single image
}

// §5.4 formPage (R-F4): one of the four form pages, read by route. formKind decides the form.
export type FormPageKind = 'partner' | 'wholesale' | 'contact' | 'application'
export interface FormPageContent {
  heading: string
  intro: string // rich text markup (trusted editors), rendered with v-html
  formKind: FormPageKind
  metaDescription: string
  shareImage: MediaImage | null // §5.10 "Share image": og:image / twitter:image
}

// §5.10 contentPage (R-F8): an editor page under the Startseite. heading = node name; metaTitle ""
// means the page builds `{heading} – Smoke MKK` itself.
export interface ContentPageContent {
  heading: string
  body: string // rich text markup (trusted editors), rendered with v-html
  metaTitle: string
  metaDescription: string
  shareImage: MediaImage | null // §5.10 "Share image": og:image / twitter:image
}

// §5.10: GET /api/_content/page/{slug} answers by the node's type; any other type is 404.
export type PageContent =
  | ({ contentType: 'formPage' } & FormPageContent)
  | ({ contentType: 'contentPage' } & ContentPageContent)

// §5.4 job: a published job whose `active` toggle is on. `id` is the node key (GUID), the
// ApplicationForm.jobId the backend checks.
export interface JobContent {
  id: string
  title: string // node name
  place: string
  scope: string
  body: string // rich text markup
}

// §5.5 (R-F5): GET /api/_content/preview — true while the request carries a valid preview cookie.
export interface PreviewState {
  active: boolean
}
