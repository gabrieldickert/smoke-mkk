// backofficeEntryPoint (docs/PLAN.md §5.17 A4, ticket R-B26): mandatory two-factor sign-in, the client half. After sign-in it
// asks GET /umbraco/management/api/v1/smoke/two-factor; when the server requires 2FA (UMBRACO_REQUIRE_2FA=true) and this user
// has none, it opens Umbraco's own "enable provider" dialog for SmokeTotp and opens it again whenever it is closed without
// finishing. The trust boundary is the server (TwoFactorRequired in Program.cs answers 403 to everything else), so this file
// is only the way there. After a finished setup the page reloads once (the shell's first requests were refused). With the
// switch off (dev default) it does nothing.
import { UmbContextConsumerController } from '@umbraco-cms/backoffice/context-api';
import { UMB_AUTH_CONTEXT } from '@umbraco-cms/backoffice/auth';
import { umbOpenModal } from '@umbraco-cms/backoffice/modal';
import { UMB_CURRENT_USER_MFA_ENABLE_PROVIDER_MODAL } from '@umbraco-cms/backoffice/current-user';

const STATUS_URL = '/umbraco/management/api/v1/smoke/two-factor';

async function status(auth) {
  const token = await auth.getLatestToken();
  const res = await fetch(STATUS_URL, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
  return res.ok ? res.json() : null;
}

export const onInit = (host) => {
  let running = false;
  new UmbContextConsumerController(host, UMB_AUTH_CONTEXT, async (auth) => {
    if (!auth || running) return;
    running = true;
    let opened = false;
    let s = null;
    try {
      for (s = await status(auth); s?.required && !s.enabled; s = await status(auth)) {
        opened = true;
        try {
          await umbOpenModal(host, UMB_CURRENT_USER_MFA_ENABLE_PROVIDER_MODAL, {
            data: { providerName: 'SmokeTotp', displayName: 'Authenticator-App' },
          });
        } catch {
          // closed without finishing: ask the server again, which reopens it while 2FA is still missing
        }
      }
    } finally {
      running = false;
    }
    // The shell loaded its trees and dashboards while the server still answered 403; reload once so they come back.
    if (opened && s?.enabled) setTimeout(() => location.reload(), 1500);
  });
};
