// Setup screen of the "SmokeTotp" two-factor provider (docs/PLAN.md §5.17 A4, ticket R-B26). Umbraco 17's current-user MFA
// dialog renders it through the mfaLoginProvider extension (forProviderName "SmokeTotp") with the props providerName,
// displayName, callback(providerName, code, secret) and close. It loads GET /umbraco/management/api/v1/user/current/2fa/SmokeTotp
// (Umbraco's setup route → SmokeTotpProvider.GetSetupDataAsync: secret, groupedSecret, otpauthUri) and shows the key as grouped
// Base32 text plus the otpauth:// link — no QR library (PRÜFEN: a QR code later if OMS wants it). The first code and the secret
// go back through Umbraco's own callback, which enables the provider. With UMBRACO_REQUIRE_2FA on (GET …/smoke/two-factor),
// a hint says it is mandatory and "Abmelden" is offered, because the dialog cannot be dismissed (two-factor-required.js).
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css, nothing } from '@umbraco-cms/backoffice/external/lit';
import { UMB_AUTH_CONTEXT } from '@umbraco-cms/backoffice/auth';
import { UMB_NOTIFICATION_CONTEXT } from '@umbraco-cms/backoffice/notification';

const API = '/umbraco/management/api/v1';

export default class SmokeTotpSetupElement extends UmbLitElement {
  static properties = {
    providerName: { attribute: false },
    displayName: { attribute: false },
    callback: { attribute: false },
    close: { attribute: false },
    _setup: { state: true },
    _required: { state: true },
    _failed: { state: true },
    _error: { state: true },
    _busy: { state: true },
  };

  #auth;
  #notify;

  constructor() {
    super();
    this.providerName = '';
    this.displayName = '';
    this.callback = async () => ({});
    this.close = () => {};
    this._setup = null;
    this._required = false;
    this._failed = false;
    this._error = '';
    this._busy = false;
    this.consumeContext(UMB_NOTIFICATION_CONTEXT, (n) => (this.#notify = n));
    this.consumeContext(UMB_AUTH_CONTEXT, (auth) => {
      this.#auth = auth;
      this.#load();
    });
  }

  async #get(path) {
    const token = await this.#auth?.getLatestToken();
    const res = await fetch(API + path, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
    if (!res.ok) throw new Error(String(res.status));
    return res.json();
  }

  async #load() {
    try {
      const [setup, status] = await Promise.all([
        this.#get(`/user/current/2fa/${encodeURIComponent(this.providerName || 'SmokeTotp')}`),
        this.#get('/smoke/two-factor').catch(() => null),
      ]);
      if (!setup?.secret) throw new Error('no secret');
      this._setup = setup;
      this._required = !!status?.required;
    } catch {
      this._failed = true;
    }
  }

  async #submit(e) {
    e.preventDefault();
    const code = new FormData(e.target).get('code')?.toString().replace(/\s/g, '') ?? '';
    if (!/^\d{6}$/.test(code)) {
      this._error = 'Bitte gib den 6-stelligen Code aus der App ein.';
      return;
    }
    this._busy = true;
    this._error = '';
    const { error } = (await this.callback(this.providerName, code, this._setup.secret)) ?? {};
    this._busy = false;
    if (error) {
      this._error = error?.problemDetails?.operationStatus === 'InvalidCode'
        ? 'Der Code stimmt nicht. Prüfe, ob die Uhrzeit auf dem Handy stimmt, und versuch es mit dem nächsten Code.'
        : 'Die Einrichtung hat nicht geklappt. Bitte versuch es noch einmal.';
      return;
    }
    this.#notify?.peek('positive', { data: { headline: this.displayName, message: 'Die Zwei-Faktor-Anmeldung ist eingerichtet.' } });
    this.close();
  }

  async #signOut() {
    await this.#auth?.signOut();
  }

  static styles = css`
    :host { display: block; height: 100%; color: var(--uui-color-text); }
    form { height: 100%; }
    p, ol { line-height: 1.5; margin: 0 0 var(--uui-size-space-4); }
    ol { padding-left: 1.25em; }
    li { margin-bottom: var(--uui-size-space-4); }
    .key { display: block; font-family: ui-monospace, Consolas, monospace; font-size: 1.15rem; letter-spacing: 0.05em;
      padding: var(--uui-size-space-3); margin-top: var(--uui-size-space-2); background: var(--uui-color-surface-alt);
      border-radius: var(--uui-border-radius); user-select: all; word-break: break-word; }
    .hint { color: var(--uui-color-text-alt); }
    .required { font-weight: 600; }
    .error { color: var(--uui-color-danger-standalone); font-weight: 600; }
    a { color: var(--uui-color-interactive); }
    a:focus-visible { outline: 2px solid var(--uui-color-focus); outline-offset: 2px; }
    #code { width: 100%; max-width: 220px; }
  `;

  render() {
    const actions = html`
      ${this._required
        ? html`<uui-button look="secondary" label="Abmelden" @click=${this.#signOut}>Abmelden</uui-button>`
        : html`<uui-button look="secondary" label=${this.localize.term('general_close')} @click=${this.close}></uui-button>`}
    `;
    if (this._failed) {
      return html`<umb-body-layout headline=${this.displayName}>
        <uui-box><p class="error" role="alert">Die Einrichtung konnte nicht geladen werden. Bitte lade die Seite neu.</p></uui-box>
        <div slot="actions">${actions}</div>
      </umb-body-layout>`;
    }
    if (!this._setup) return html`<uui-loader-bar></uui-loader-bar>`;
    return html`<form @submit=${this.#submit} novalidate>
      <umb-body-layout headline=${this.displayName}>
        <uui-box>
          ${this._required
            ? html`<p class="required">Die Zwei-Faktor-Anmeldung ist Pflicht. Richte sie jetzt ein, dann kannst du weiterarbeiten.</p>`
            : nothing}
          <ol>
            <li>Öffne eine Authenticator-App auf deinem Handy (z. B. Google Authenticator, Microsoft Authenticator oder 2FAS) und füge ein Konto mit diesem Schlüssel hinzu:
              <code class="key" aria-label="Schlüssel">${this._setup.groupedSecret}</code>
              <span class="hint">Auf dem Handy geht auch: <a href=${this._setup.otpauthUri}>Link in der Authenticator-App öffnen</a></span>
            </li>
            <li>
              <uui-label for="code" required>Gib den 6-stelligen Code aus der App ein:</uui-label><br />
              <uui-input id="code" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="7"
                label="6-stelliger Code" ?disabled=${this._busy}></uui-input>
            </li>
          </ol>
          ${this._error ? html`<p class="error" role="alert">${this._error}</p>` : nothing}
        </uui-box>
        <div slot="actions">
          ${actions}
          <uui-button type="submit" look="primary" label="Einrichten" .state=${this._busy ? 'waiting' : undefined}>Einrichten</uui-button>
        </div>
      </umb-body-layout>
    </form>`;
  }
}

if (!customElements.get('smoke-totp-setup')) customElements.define('smoke-totp-setup', SmokeTotpSetupElement);
