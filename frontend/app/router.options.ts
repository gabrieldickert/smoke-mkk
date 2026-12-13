// The alpha's router scrollBehavior (src/router.ts), docs/PLAN.md §4.3 "Rebuild": hash links such
// as /#standorte land clear of the sticky header, back/forward restore the position, other
// navigations start at the top.
import type { RouterConfig } from '@nuxt/schema'

export default {
  async scrollBehavior(to, _from, savedPosition) {
    // The page fade (nuxt.config pageTransition, mode out-in) keeps the old page in the DOM while it
    // fades out. Scrolling before it is gone clamps to the old page's height (back would land at
    // the top) and jumps the page that is fading out, so wait until no .fade-leave-active is left.
    await new Promise<void>(function check(resolve) {
      requestAnimationFrame(() => (document.querySelector('.fade-leave-active') ? check(resolve) : resolve()))
    })
    if (savedPosition) return savedPosition
    if (to.hash) {
      // The new page may still be in async setup (Suspense) when the old one is gone, so wait for
      // the target to exist; give up after ~3 s (R-FX2).
      const until = performance.now() + 3000
      await new Promise<void>(function check(resolve) {
        requestAnimationFrame(() =>
          document.querySelector(to.hash) || performance.now() > until ? resolve() : check(resolve),
        )
      })
      const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches
      // top: the sticky header (64 px, 86 px from lg since F36) + 16 px gap; the router ignores
      // CSS scroll-margin, so the header is measured.
      const header = document.querySelector('header')?.offsetHeight ?? 64
      return { el: to.hash, top: header + 16, behavior: reduce ? 'auto' : 'smooth' }
    }
    return { top: 0 }
  },
} satisfies RouterConfig
