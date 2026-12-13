// "Produktwünsche" dashboard in Content, after Willkommen (docs/PLAN.md §5.17 B12, ticket R-B27). No build step.
// One fetch: the ranking route (every wish with its vote count, most votes first). Counts exist only here, never in the
// public API. Each name links to the wish in the content tree, where editors publish or delete it.
// Same token pattern as the welcome dashboard: getLatestToken() refreshes the httpOnly cookie, the server reads the cookie.
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css } from '@umbraco-cms/backoffice/external/lit';
import { UMB_AUTH_CONTEXT } from '@umbraco-cms/backoffice/auth';

const RANKING_URL = '/umbraco/management/api/v1/smoke/product-wishes/ranking';

export default class SmokeProductWishesDashboard extends UmbLitElement {
  static properties = { _wishes: { state: true }, _failed: { state: true } };

  constructor() {
    super();
    this._wishes = null;
    this._failed = false;
    this.consumeContext(UMB_AUTH_CONTEXT, (auth) => this.#load(auth));
  }

  async #load(auth) {
    try {
      const token = await auth?.getLatestToken();
      const res = await fetch(RANKING_URL, { credentials: 'include', headers: { Authorization: `Bearer ${token}` } });
      if (!res.ok) throw new Error(String(res.status));
      this._wishes = await res.json();
    } catch {
      this._failed = true;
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
      padding: 8px 24px 24px;
    }
    h1 { font-size: 1.6rem; font-weight: 700; margin: 16px 0 8px; }
    p { margin: 0 0 16px; color: var(--uui-color-text-alt); line-height: 1.5; }
    table { width: 100%; border-collapse: collapse; }
    th, td { text-align: left; padding: 8px 12px 8px 0; border-bottom: 1px solid var(--uui-color-border); }
    th { font-weight: 700; }
    td:first-child { overflow-wrap: anywhere; }
    th:last-child, td:last-child { white-space: nowrap; padding-right: 0; }
    td.votes, th.votes { text-align: right; padding-right: 24px; font-variant-numeric: tabular-nums; }
    a { color: var(--uui-color-interactive); text-decoration: underline; text-underline-offset: 3px; border-radius: 3px; }
    a:hover { color: var(--uui-color-interactive-emphasis); }
    a:focus-visible { outline: 2px solid var(--uui-color-focus); outline-offset: 3px; }
    .draft { color: var(--uui-color-text-alt); }
  `;

  #table() {
    if (this._failed) return html`<p role="alert">Die Liste konnte nicht geladen werden.</p>`;
    if (this._wishes === null) return html`<uui-loader></uui-loader>`;
    if (this._wishes.length === 0) return html`<p>Noch keine Wünsche.</p>`;
    return html`
      <table>
        <thead><tr><th scope="col">Wunsch</th><th scope="col" class="votes">Stimmen</th><th scope="col">Status</th></tr></thead>
        <tbody>
          ${this._wishes.map((w) => html`
            <tr>
              <td><a href="/umbraco/section/content/workspace/document/edit/${w.key}">${w.name}</a></td>
              <td class="votes">${w.votes}</td>
              <td class=${w.published ? '' : 'draft'}>${w.published ? 'Veröffentlicht' : 'Nicht veröffentlicht'}</td>
            </tr>`)}
        </tbody>
      </table>`;
  }

  render() {
    return html`
      <section class="card">
        <h1>Produktwünsche</h1>
        <p>Vorschläge der Besucher, die meisten Stimmen zuerst. Neue Wünsche sind nicht veröffentlicht: Veröffentliche sie, damit andere dafür stimmen können, oder lösche sie.</p>
        ${this.#table()}
      </section>
    `;
  }
}

if (!customElements.get('smoke-product-wishes-dashboard')) {
  customElements.define('smoke-product-wishes-dashboard', SmokeProductWishesDashboard);
}
