// Credit line in the section sidebar (docs/PLAN.md §9.1 R-B18): a `sectionSidebarApp` with the lowest weight, so it
// renders last, under the tree. It lives inside the sidebar column, so it can never reach the workspace's Save/Publish
// bar. Colours are the active theme's tokens (text-alt on surface, the sidebar background), so it reads in every theme.
// Copy decided in §9.1 R-B18; the same line is in SmokeLogin/login.js.
//
// Bottom placement without touching Umbraco: the host is sticky with `top: 100%`, which pushes it down to the bottom
// of the sidebar's scroll container while the tree is short. With a long tree its natural place is after the tree,
// so it shows only when scrolled to the end and never covers a tree item.
const html = `
<style>
  :host {
    display: block;
    position: sticky;
    top: 100%;
    padding: 16px var(--uui-size-space-5, 18px) 12px;
    color: var(--uui-color-text-alt);
    font-size: 12px;
    line-height: 1.5;
    text-align: center;
  }
  .nowrap { white-space: nowrap; }
  a { color: inherit; text-decoration: none; border-radius: 2px; white-space: nowrap; }
  a:hover { text-decoration: underline; }
  a:focus-visible { outline: 2px solid var(--uui-color-focus); outline-offset: 2px; }
</style>
<footer>Erstellt von <span class="nowrap">Gabriel Dickert&nbsp;<span aria-hidden="true">·</span></span>
<a href="mailto:gabrieldickert@googlemail.com">gabrieldickert@googlemail.com</a></footer>`;

export default class SmokeCredit extends HTMLElement {
  constructor() {
    super();
    this.attachShadow({ mode: 'open' }).innerHTML = html;
  }
}
if (!customElements.get('smoke-credit')) customElements.define('smoke-credit', SmokeCredit);
