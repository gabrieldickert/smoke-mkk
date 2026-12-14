// §5.17 maintenance mode (R-F19), shared by the Nitro gate (server/middleware/maintenance.ts) and
// app.vue. State per request: 'locked' = mode on, no valid pass; 'pass' = mode on, valid pass
// (the bar shows); null = mode off. The legal pages stay reachable while locked (legal floor).
export type MaintenanceState = 'locked' | 'pass' | null

const OPEN_PAGES = new Set(['/impressum', '/datenschutz'])

export const isOpenPage = (path: string) => OPEN_PAGES.has(path.replace(/\/+$/, '') || '/')
