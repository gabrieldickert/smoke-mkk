// Auto-rotation shared by the word slider (pages/index.vue, docs/PLAN.md §4.3 "Website draft" 3) and the
// machine carousel (MachineTypes, item 5). Owner, 2026-12-06; WCAG 2.2.2 and ui-ux-pro-max
// "Auto-Rotating Content Controls":
// - the next item every ROTATION_MS while `running`: the visitor has not stopped it (`playing`),
//   the pointer is not over `root`, keyboard focus is not inside it and `root` is on screen
//   (IntersectionObserver): no timer off screen;
// - the first arrow click (`step`) stops it for good: the WCAG 2.2.2 stop mechanism (owner,
//   2026-12-06: no pause/play button on either);
// - under prefers-reduced-motion it does not start (a preference switched mid-rotation stops it).
// `slideClass(i)` drives the slide transition in main.css (.slide-in / .slide-out / .slide-idle):
// the new item slides in from the side of travel (`dir`), the old one out the other side.
import { useReducedMotion } from 'motion-v'
import { computed, onMounted, onUnmounted, ref, watch, type Ref } from 'vue'

// One interval for both (F49, owner 2026-12-06): the word slider and the machine carousel advance in step.
export const ROTATION_MS = 4000

export function useRotation(total: number, root: Ref<HTMLElement | null>) {
  const count = Math.max(1, total) // an editor may leave a list empty: never % 0
  const index = ref(0)
  const from = ref<number | null>(null) // the item sliding out; null until the first change
  const dir = ref<1 | -1>(1)

  const reduceMotion = useReducedMotion()
  // SSR renders the first item at rest; nothing runs before onMounted (onScreen starts false), and
  // the reduced-motion check happens there, in the browser.
  const playing = ref(true)
  const hovered = ref(false)
  const focusHeld = ref(false)
  const onScreen = ref(false)
  const running = computed(() => playing.value && !hovered.value && !focusHeld.value && onScreen.value)

  watch(reduceMotion, (reduce) => {
    if (reduce) playing.value = false
  })

  let timer: ReturnType<typeof setInterval> | undefined
  watch(running, (run) => {
    clearInterval(timer)
    timer = run ? setInterval(() => go(1), ROTATION_MS) : undefined
  })

  // The state is set at once; the animation only follows it (a click mid-slide simply restarts it).
  function go(by: number) {
    from.value = index.value
    dir.value = by < 0 ? -1 : 1
    index.value = (index.value + by + count) % count
  }
  function step(by: number) {
    playing.value = false
    go(by)
  }

  const slideClass = (i: number) =>
    i === index.value
      ? from.value === null
        ? ''
        : 'slide-in'
      : i === from.value
        ? 'slide-out'
        : 'slide-idle'

  // Keyboard focus inside pauses; mouse clicks focus buttons too, but not :focus-visible, so a
  // clicked arrow does not count as focus (it stops the rotation anyway).
  const listeners = {
    mouseenter: () => (hovered.value = true),
    mouseleave: () => (hovered.value = false),
    focusin: (e: FocusEvent) => {
      const t = e.target as HTMLElement
      focusHeld.value = t.matches(':focus-visible')
    },
    focusout: (e: FocusEvent) => {
      if (!root.value?.contains(e.relatedTarget as Node | null)) focusHeld.value = false
    },
  }

  let observer: IntersectionObserver | null = null
  onMounted(() => {
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) playing.value = false
    observer = new IntersectionObserver((entries) => {
      const e = entries[entries.length - 1]
      if (e) onScreen.value = e.isIntersecting
    })
    if (root.value) observer.observe(root.value)
  })
  onUnmounted(() => {
    observer?.disconnect()
    clearInterval(timer)
  })

  return { index, dir, playing, step, slideClass, listeners }
}
