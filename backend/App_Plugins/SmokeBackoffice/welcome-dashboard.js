// Welcome dashboard, first in Content (docs/PLAN.md §5.9, texts §6 dashboard.*).
// No build step, no data fetching. UmbLitElement, not a plain HTMLElement: Umbraco provides its
// view context on the dashboard element (provideContext), which only a controller host has.
// Colours come from the active theme's --uui-color-* tokens, so it reads in every theme; the
// wordmark sits on the header colour, which is dark in every built-in theme.
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css } from '@umbraco-cms/backoffice/external/lit';

export default class SmokeWelcomeDashboard extends UmbLitElement {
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
            <li>Einstellungen – Instagram, E-Mail, Ampel-Schwelle, Altersabfrage.</li>
            <li>Bestände, Preise und Produktnamen änderst du in Vendon Cloud, nicht hier.</li>
          </ul>
          <a href="/" target="_blank" rel="noopener">Website öffnen</a>
        </div>
      </section>
    `;
  }
}

if (!customElements.get('smoke-welcome-dashboard')) {
  customElements.define('smoke-welcome-dashboard', SmokeWelcomeDashboard);
}
