// appEntryPoint (docs/PLAN.md §9.1 R-B18 "Default theme"): a browser without a stored theme gets Smoke.Theme.
// Umbraco keeps the choice per browser in localStorage `umb-theme-alias` and has no default setting. It also
// removes that key when "Light" is picked (the Light manifest has no CSS), so an unset key does not mean "never
// chosen": the marker `smoke-theme-default` records that this browser has had a theme decision, and from then on
// this code never touches the theme again. A user who picks any other theme, Light included, keeps it.
// ponytail: relies on Umbraco 17.8.2's key name and theme context; re-check both after an upgrade.
import { UMB_THEME_CONTEXT } from '@umbraco-cms/backoffice/themes';
import { UmbContextConsumer } from '@umbraco-cms/backoffice/context-api';

const KEY = 'umb-theme-alias';
const MARK = 'smoke-theme-default';

export const onInit = (host) => {
  if (localStorage.getItem(MARK)) return;
  localStorage.setItem(MARK, '1');
  if (localStorage.getItem(KEY)) return;
  localStorage.setItem(KEY, 'Smoke.Theme');
  // The theme context has already read the empty key, so tell it once, from a plain one-shot consumer and
  // after the current task. Tried first and dropped: an UmbContextConsumerController on the entry point's host
  // calling setThemeByAlias synchronously; with it the content tree did not load its items after sign-in.
  const consumer = new UmbContextConsumer(host.getHostElement?.() ?? host, UMB_THEME_CONTEXT, (ctx) => {
    if (!ctx) return;
    setTimeout(() => {
      ctx.setThemeByAlias('Smoke.Theme');
      consumer.destroy();
    });
  });
  consumer.hostConnected();
};
