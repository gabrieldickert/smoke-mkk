// Types for the two node:crypto functions server/utils/preview.ts uses (§5.5 preview token). The
// project has no @types/node (docs/PLAN.md §10: no dependency without a PM decision), and the server
// tsconfig's webworker lib has no node:crypto. Under shared/ because both the server and the app
// project (which sees the server routes through Nitro's route types) must find it.
// ponytail: hand-written subset; if @types/node is ever added as a dev dependency, delete this file.
declare module 'node:crypto' {
  interface Hmac {
    update(data: string, inputEncoding: 'utf8'): Hmac
    digest(encoding: 'base64url'): string
  }
  export function createHmac(algorithm: 'sha256', key: string): Hmac
  export function timingSafeEqual(a: ArrayBufferView, b: ArrayBufferView): boolean
}
