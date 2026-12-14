// Welcome dashboard, first in Content (docs/PLAN.md §5.9, texts §6 dashboard.*).
// No build step. Two fetches: the Vendon button (R-B20, §5.7 "Manual pass", copy §5.9) and the count of Vendon
// machines no location has yet (R-B23, §5.14), read on load and again after each manual pass.
// §5.17 Maintenance mode (R-B31): while the published settings have maintenanceMode on, a line and the button
// "Website ansehen" (POST …/smoke/maintenance-pass, opens the returned URL in a new tab). The switch is read with
// Umbraco's own Management API: the root node of the settings document type (key from uSync settings.config), its
// published version. A failed read shows nothing.
// UmbLitElement, not a plain HTMLElement: Umbraco provides its
// view context on the dashboard element (provideContext), which only a controller host has.
// Colours come from the active theme's --uui-color-* tokens, so it reads in every theme; the
// wordmark sits on the header colour, which is dark in every built-in theme.
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css } from '@umbraco-cms/backoffice/external/lit';
import { UMB_AUTH_CONTEXT } from '@umbraco-cms/backoffice/auth';

const SYNC_URL = '/umbraco/management/api/v1/smoke/vendon-sync';
const UNASSIGNED_URL = '/umbraco/management/api/v1/smoke/vendon-machines/unassigned';
const PASS_URL = '/umbraco/management/api/v1/smoke/maintenance-pass';
const API = '/umbraco/management/api/v1';
const SETTINGS_TYPE = '51531542-6758-4e91-b03f-9f423098b5ad';   // uSync ContentTypes/settings.config
const RESULT = {
  409: 'Ein Abgleich läuft gerade schon. Versuch es gleich noch einmal.',
  502: 'Vendon ist gerade nicht erreichbar. Versuch es später noch einmal.',
  503: 'Vendon ist nicht eingerichtet.',
};
const FAILED = 'Der Abgleich ist fehlgeschlagen.';

export default class SmokeWelcomeDashboard extends UmbLitElement {
  static properties = { _busy: { state: true }, _status: { state: true }, _unassigned: { state: true }, _maintenance: { state: true }, _passStatus: { state: true } };

  #auth;

  constructor() {
    super();
    this._busy = false;
    this._status = '';
    this._unassigned = 0;
    this._maintenance = false;
    this._passStatus = '';
    this.consumeContext(UMB_AUTH_CONTEXT, (auth) => {
      this.#auth = auth;
      this.#count();
      this.#maintenanceOn();
    });
  }

  async #get(url) {
    const token = await this.#auth?.getLatestToken();
    const res = await fetch(url, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
    if (!res.ok) throw new Error(String(res.status));
    return res.json();
  }

  // R-B31: the published settings' maintenanceMode.
  async #maintenanceOn() {
    try {
      const root = await this.#get(`${API}/tree/document/root?skip=0&take=100`);
      const settings = root.items.find((i) => i.documentType?.id === SETTINGS_TYPE);
      if (!settings) { this._maintenance = false; return; }
      const doc = await this.#get(`${API}/document/${settings.id}/published`);
      this._maintenance = doc.values?.some((v) => v.alias === 'maintenanceMode' && (v.value === true || v.value === 1 || v.value === '1')) ?? false;
    } catch {
      this._maintenance = false;
    }
  }

  // R-B31: the window opens synchronously (popup blockers), the pass URL is set once it arrives.
  async #viewSite() {
    this._passStatus = '';
    const tab = window.open('', '_blank');
    try {
      const token = await this.#auth?.getLatestToken();
      const res = await fetch(PASS_URL, { method: 'POST', credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
      if (!res.ok) throw new Error(String(res.status));
      const { url } = await res.json();
      if (tab) { tab.opener = null; tab.location.href = url; } else window.open(url, '_blank', 'noopener');
    } catch {
      tab?.close();
      this._passStatus = 'Die Vorschau konnte nicht geöffnet werden.';
    }
  }

  // §5.14: how many Vendon machines wait for a location; a failed read shows no line.
  async #count() {
    try {
      const token = await this.#auth?.getLatestToken();
      const res = await fetch(UNASSIGNED_URL, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
      this._unassigned = res.ok ? (await res.json()).length : 0;
    } catch {
      this._unassigned = 0;
    }
  }

  // Umbraco 17.8 keeps the access token in an httpOnly cookie: getLatestToken() refreshes it when due and
  // returns a placeholder, the server reads the cookie. Same pattern as Umbraco's own auth context.
  async #sync() {
    this._busy = true;
    this._status = '';
    try {
      const token = await this.#auth?.getLatestToken();
      const res = await fetch(SYNC_URL, {
        method: 'POST',
        credentials: 'include',
        headers: { Authorization: `Bearer ${token}` },
      });
      if (res.ok) {
        const { changes } = await res.json();
        this._status = changes > 0
          ? `Abgleich abgeschlossen: ${changes} Änderungen.`
          : 'Abgleich abgeschlossen: keine Änderungen.';
      } else {
        this._status = RESULT[res.status] ?? FAILED;
      }
    } catch {
      this._status = FAILED;
    } finally {
      this._busy = false;
      this.#count();
    }
  }

  static styles = css`
    :host { display: block; padding: var(--uui-size-layout-1, 24px); }
    .card {
      max-width: 760px;
      background: var(--uui-color-surface);
      color: var(--uui-color-text);
      border: 1px solid var(--uui-color-border);
      border-radius: var(--uui-border-radius-3, 9px);
      overflow: hidden;
    }
    .brand { background: var(--uui-color-header-surface); padding: 20px 24px; }
    .brand img { display: block; height: 40px; width: auto; }
    .body { padding: 8px 24px 24px; }
    h1 { font-size: 1.6rem; font-weight: 700; margin: 16px 0 8px; }
    p { margin: 0 0 16px; color: var(--uui-color-text-alt); line-height: 1.5; }
    ul { margin: 0 0 20px; padding-left: 1.2em; line-height: 1.6; }
    li + li { margin-top: 4px; }
    a {
      display: inline-block;
      font-weight: 700;
      color: var(--uui-color-interactive);
      text-decoration: underline;
      text-underline-offset: 3px;
      border-radius: 3px;
    }
    a:hover { color: var(--uui-color-interactive-emphasis); }
    a:focus-visible { outline: 2px solid var(--uui-color-focus); outline-offset: 3px; }
    .maintenance { margin-top: 24px; padding-top: 20px; border-top: 1px solid var(--uui-color-border); }
    .maintenance p:first-child { color: var(--uui-color-text); font-weight: 700; margin-bottom: 12px; }
    .vendon { margin-top: 24px; padding-top: 20px; border-top: 1px solid var(--uui-color-border); }
    .vendon p { margin-bottom: 12px; }
    .vendon .unassigned { color: var(--uui-color-text); font-weight: 700; }
    .status { margin: 12px 0 0; color: var(--uui-color-text); min-height: 1.5em; }
  `;

  render() {
    return html`
      <section class="card">
        <div class="brand">
          <img src="/App_Plugins/SmokeBackoffice/logo-vereinfacht.svg" alt="Smoke MKK" width="204" height="40">
        </div>
        <div class="body">
          <h1>Willkommen bei Smoke MKK</h1>
          <p>Hier pflegst du die Texte der Website, die Standorte und die Einstellungen.</p>
          <ul>
            <li>Startseite – Texte und Abschnitte bearbeiten, Reihenfolge per Ziehen ändern.</li>
            <li>Standorte – Notiz, Zugang und Foto je Standort. Adresse und Automaten kommen aus Vendon.</li>
            <li>Einstellungen – Instagram, TikTok, E-Mail, Ampel-Schwelle, Altersabfrage.</li>
            <li>Bestände, Preise und Produktnamen änderst du in Vendon Cloud, nicht hier.</li>
          </ul>
          <a href="/" target="_blank" rel="noopener">Website öffnen</a>
          ${this._maintenance ? html`<div class="maintenance">
            <p>Die Website ist im Wartungsmodus. Besucher sehen nur die Wartungsseite.</p>
            <uui-button look="primary" label="Website ansehen" @click=${() => this.#viewSite()}></uui-button>
            <p class="status" role="status">${this._passStatus}</p>
          </div>` : ''}
          <div class="vendon">
            <p>Adressen und Automaten werden alle 5 Minuten mit Vendon abgeglichen. Neue Automaten erscheinen in der Auswahl beim Standort.</p>
            ${this._unassigned > 0 ? html`<p class="unassigned">${this._unassigned === 1
              ? '1 Automat aus Vendon ist noch keinem Standort zugeordnet.'
              : `${this._unassigned} Automaten aus Vendon sind noch keinem Standort zugeordnet.`}</p>` : ''}
            <uui-button look="primary" ?disabled=${this._busy} @click=${() => this.#sync()}
              label=${this._busy ? 'Abgleich läuft …' : 'Jetzt mit Vendon abgleichen'}></uui-button>
            <p class="status" role="status">${this._status}</p>
          </div>
        </div>
      </section>
    `;
  }
}

if (!customElements.get('smoke-welcome-dashboard')) {
  customElements.define('smoke-welcome-dashboard', SmokeWelcomeDashboard);
}
