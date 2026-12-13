// appEntryPoint (docs/PLAN.md §5.8, R-B16): loads before sign-in (allowPublicAccess) on the login app and in the
// backoffice app, and does three things once:
// 1. adds login.css to the document: fonts, --umb-login-* properties and the light-DOM login form;
// 2. adopts auth.css into the shadow roots of the auth screens' own elements (TAGS). Their heading, buttons and
//    links live in shadow DOM and expose no property for font-family, text-transform or the heading colour, so
//    a document stylesheet cannot reach them. None of these tags renders on a signed-in screen:
//    umb-auth-view / umb-auth-provider-default are the logged-out page (/umbraco/logout) and the
//    session-timeout dialog;
// 3. puts the credit line (docs/PLAN.md §9.1 R-B18) at the bottom of the form column (#content-container) of
//    umb-auth-layout (login, forgot/reset password, 2FA, invite) and umb-auth-view (logged-out page, timeout
//    dialog). A CSS pseudo-element cannot hold the mailto link, so it is one appended <footer>, re-checked after
//    every Lit update of those two elements (idempotent);
// 4. gives uui-button one rule (BUTTON_CSS) that lets two custom properties through to its inner <button>. Their
//    fallbacks are the browser defaults for a <button>, so every uui-button that does not set them, i.e. every
//    one outside the auth screens, renders exactly as before.
//
// ponytail: tag names, ids (#content-container) and the Lit `elementStyles` hook are Umbraco 17.8.2's (Umbraco.Web.UI.Login/src/
// components, src/packages/core/auth/components, @umbraco-ui/uui button). An upgrade may rename them; the
// screens then fall back to login.css only. Upgrade path: Umbraco exposing ::part() or properties for these,
// which would make this CSS-only again.
const TAGS = [
  'umb-auth-layout', 'umb-login-page', 'umb-reset-password-page', 'umb-new-password-page',
  'umb-new-password-layout', 'umb-invite-page', 'umb-mfa-page', 'umb-confirmation-layout',
  'umb-error-layout', 'umb-back-to-login-button', 'umb-auth-view', 'umb-auth-provider-default',
];
const CREDIT_HOSTS = ['umb-auth-layout', 'umb-auth-view'];
const BUTTON_CSS =
  '#button{text-transform:var(--smoke-button-transform,none);letter-spacing:var(--smoke-button-tracking,normal)}';

const sheet = new CSSStyleSheet();
const buttonSheet = new CSSStyleSheet();
buttonSheet.replaceSync(BUTTON_CSS);

const adopt = (root, s) => {
  if (root && !root.adoptedStyleSheets.includes(s)) root.adoptedStyleSheets = [...root.adoptedStyleSheets, s];
};
// Copy decided in docs/PLAN.md §9.1 R-B18; the same line is in SmokeBackoffice/credit.js.
const credit = (root) => {
  const column = root?.getElementById('content-container');
  if (!column || root.getElementById('smoke-credit')) return;
  const footer = document.createElement('footer');
  footer.id = 'smoke-credit';
  footer.innerHTML = 'Erstellt von <span class="nowrap">Gabriel Dickert&nbsp;<span aria-hidden="true">·</span></span> '
    + '<a href="mailto:gabrieldickert@googlemail.com">gabrieldickert@googlemail.com</a>';
  column.append(footer);
};

// Instances that already exist (the login page renders before entry points run); later ones get the sheets
// from their class's Lit styles.
const walk = (root) => {
  for (const el of root.querySelectorAll('*')) {
    if (TAGS.includes(el.localName)) adopt(el.shadowRoot, sheet);
    if (CREDIT_HOSTS.includes(el.localName)) credit(el.shadowRoot);
    else if (el.localName === 'uui-button') adopt(el.shadowRoot, buttonSheet);
    if (el.shadowRoot) walk(el.shadowRoot);
  }
};
const hook = (tag, s) =>
  customElements.whenDefined(tag).then((ctor) => {
    if (Array.isArray(ctor.elementStyles) && !ctor.elementStyles.includes(s)) ctor.elementStyles.push(s);
    walk(document);
  });

export const onInit = async () => {
  if (document.getElementById('smoke-login-css')) return;
  const link = document.createElement('link');
  link.id = 'smoke-login-css';
  link.rel = 'stylesheet';
  link.href = '/App_Plugins/SmokeLogin/login.css';
  document.head.appendChild(link);

  await sheet.replace(await (await fetch('/App_Plugins/SmokeLogin/auth.css')).text());
  hook('uui-button', buttonSheet);
  for (const tag of TAGS) hook(tag, sheet);
  for (const tag of CREDIT_HOSTS)
    customElements.whenDefined(tag).then((ctor) => {
      const updated = ctor.prototype.updated;
      ctor.prototype.updated = function (changed) {
        updated?.call(this, changed);
        credit(this.shadowRoot);
      };
      walk(document);
    });
};
