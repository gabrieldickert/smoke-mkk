/// <reference types="vite/client" />

interface ImportMetaEnv {
  // GA4 measurement id (docs/PLAN.md §4.3 F44); build-time, unset = no analytics at all.
  readonly VITE_GA_MEASUREMENT_ID?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
