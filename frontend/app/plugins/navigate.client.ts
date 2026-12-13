// §5.11 (R-F12): every client-side route change tells the editor's code (and anything else listening)
// via `window` event `smoke:navigate`, `detail: { path }`. Not for the first page load (the full load
// is its own page view), not for a failed or duplicate navigation, not for a hash-only jump on the
// same page (e.g. /#standorte). Fires regardless of consent: the event carries only the path, and
// without consent no listener of the editor's exists.
import { START_LOCATION } from 'vue-router'

export default defineNuxtPlugin((nuxtApp) => {
  nuxtApp.$router.afterEach((to, from, failure) => {
    if (failure || from === START_LOCATION || to.path === from.path) return
    window.dispatchEvent(new CustomEvent('smoke:navigate', { detail: { path: to.path } }))
  })
})
