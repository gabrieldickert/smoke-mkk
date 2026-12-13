// "Automaten aus Vendon" property editor UI on `location` (docs/PLAN.md §5.14, tickets R-B23/R-B26; copy verbatim from §5.14).
// One line per machine: the Vendon name as is (it already carries [NN] and the address, R-B26).
// Lists the Vendon machines no location has yet (GET /umbraco/management/api/v1/smoke/vendon-machines/unassigned, the
// backoffice token as in the welcome dashboard) as checkboxes. The value is the checked numbers, e.g. [40, 41]. The server
// (LocationMachines in Vendon.cs) creates the unpublished machine children on save, fills the address and clears the value;
// when the value goes back to empty after a save, the list is fetched again, so the created machines drop out.
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css } from '@umbraco-cms/backoffice/external/lit';
import { UMB_AUTH_CONTEXT } from '@umbraco-cms/backoffice/auth';
import { UmbChangeEvent } from '@umbraco-cms/backoffice/event';

const LIST_URL = '/umbraco/management/api/v1/smoke/vendon-machines/unassigned';

export default class SmokeVendonMachinesElement extends UmbLitElement {
  static properties = {
    value: { attribute: false },
    config: { attribute: false },
    readonly: { type: Boolean },
    _machines: { state: true },
    _failed: { state: true },
  };

  #auth;

  constructor() {
    super();
    this._machines = null; // null = loading (or failed, see _failed)
    this._failed = false;
    this.consumeContext(UMB_AUTH_CONTEXT, (auth) => {
      this.#auth = auth;
      this.#load();
    });
  }

  get #checked() {
    return Array.isArray(this.value) ? this.value.filter((n) => Number.isInteger(n)) : [];
  }

  async #load() {
    this._machines = null;
    this._failed = false;
    try {
      const token = await this.#auth?.getLatestToken();
      const res = await fetch(LIST_URL, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
      const list = res.ok ? await res.json() : null;
      if (Array.isArray(list)) this._machines = list;
      else this._failed = true;
    } catch {
      this._failed = true;
    }
  }

  updated(changed) {
    if (!changed.has('value')) return;
    const before = changed.get('value');
    if (Array.isArray(before) && before.length > 0 && this.#checked.length === 0) this.#load();
  }

  #toggle(number, on) {
    const rest = this.#checked.filter((n) => n !== number);
    this.value = on ? [...rest, number].sort((a, b) => a - b) : rest;
    this.dispatchEvent(new UmbChangeEvent());
  }

  static styles = css`
    :host { display: block; color: var(--uui-color-text); }
    ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 6px; }
    .empty { margin: 0; color: var(--uui-color-text-alt); line-height: 1.5; }
  `;

  render() {
    if (this._failed) return html`<p class="empty" role="alert">Die Liste konnte nicht geladen werden.</p>`;
    if (!this._machines) return html`<p class="empty" role="status">Lade Automaten aus Vendon …</p>`;
    if (this._machines.length === 0) return html`<p class="empty">Alle Automaten aus Vendon sind einem Standort zugeordnet.</p>`;
    const checked = this.#checked;
    return html`<ul>
      ${this._machines.map((m) => html`<li>
        <uui-checkbox
          label=${m.name}
          ?checked=${checked.includes(m.number)}
          ?disabled=${this.readonly}
          @change=${(e) => this.#toggle(m.number, e.target.checked)}></uui-checkbox>
      </li>`)}
    </ul>`;
  }
}

if (!customElements.get('smoke-vendon-machines')) {
  customElements.define('smoke-vendon-machines', SmokeVendonMachinesElement);
}
