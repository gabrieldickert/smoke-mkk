// §5.17 maintenance mode (R-F19/R-F22): hands the Nitro gate's per-request state
// (server/middleware/maintenance.ts → event.context.maintenance) to the app once, in a plugin
// rather than app.vue, because Nuxt renders error.vue *instead of* app.vue — a 404 or error page
// needs the state too, and the client keeps it (payload) after clearError() navigates on.
import type { MaintenanceState } from '#shared/maintenance'

export default defineNuxtPlugin(() => {
  useState<MaintenanceState>('maintenance', () =>
    import.meta.server ? ((useRequestEvent()?.context.maintenance as MaintenanceState | undefined) ?? null) : null,
  )
})
