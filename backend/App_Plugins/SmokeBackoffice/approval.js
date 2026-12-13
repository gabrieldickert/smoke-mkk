// "Freigabe" property editor UI on `location` and `machine` (docs/PLAN.md §5.12, ticket R-B21; copy verbatim from §5.12).
// Approval is Umbraco's publish state: this element stores nothing (it never sets `value` or fires a change event) and
// only drives the open document workspace.
//   Freigeben  = the publishing workspace context's saveAndPublish(), i.e. the same code path as the workspace's own
//                "Speichern und veröffentlichen" button (validation, notifications, tree refresh).
//   Ausblenden = our confirm dialog (Umbraco's umbConfirmModal with the §5.12 copy), then Umbraco's publishing
//                repository unpublish for this node, followed by what the workspace's unpublish does afterwards
//                (success notification, reload, tree refresh). Not the workspace's unpublish() itself: in 17.8 that
//                always opens Umbraco's own unpublish modal, which would be a second dialog after ours.
// ponytail: built on the 17.8.x workspace/publishing context API (UMB_DOCUMENT_WORKSPACE_CONTEXT,
// UMB_DOCUMENT_PUBLISHING_WORKSPACE_CONTEXT, UmbDocumentPublishingRepository). Check this box after every Umbraco upgrade.
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { html, css, nothing } from '@umbraco-cms/backoffice/external/lit';
import {
  UMB_DOCUMENT_WORKSPACE_CONTEXT,
  UMB_DOCUMENT_PUBLISHING_WORKSPACE_CONTEXT,
  UmbDocumentPublishingRepository,
} from '@umbraco-cms/backoffice/document';
import { umbConfirmModal, umbOpenModal, UMB_DISCARD_CHANGES_MODAL } from '@umbraco-cms/backoffice/modal';
import { UmbVariantId } from '@umbraco-cms/backoffice/variant';
import { UMB_NOTIFICATION_CONTEXT } from '@umbraco-cms/backoffice/notification';
import { UMB_ACTION_EVENT_CONTEXT } from '@umbraco-cms/backoffice/action';
import { UmbRequestReloadStructureForEntityEvent } from '@umbraco-cms/backoffice/entity-action';

const PUBLISHED = ['Published', 'PublishedPendingChanges'];

export default class SmokeApprovalElement extends UmbLitElement {
  static properties = {
    value: { attribute: false },
    config: { attribute: false },
    readonly: { type: Boolean },
    _published: { state: true },
    _pending: { state: true },
    _isLocation: { state: true },
    _busy: { state: true },
  };

  #workspace;
  #publishing;

  constructor() {
    super();
    this._published = false;
    this._pending = false;
    this._isLocation = false;
    this._busy = false;
    this.consumeContext(UMB_DOCUMENT_WORKSPACE_CONTEXT, (ws) => {
      this.#workspace = ws;
      if (!ws) return;
      // Invariant documents have one variant; its state is the node's publish state.
      this.observe(ws.variants, (variants) => {
        const v = (variants ?? []).find((x) => x.segment === null) ?? variants?.[0];
        this._published = PUBLISHED.includes(v?.state);
      }, '_smokeVariants');
      this.observe(ws.structure.ownerContentTypeAlias, (alias) => { this._isLocation = alias === 'location'; }, '_smokeAlias');
    });
    this.consumeContext(UMB_DOCUMENT_PUBLISHING_WORKSPACE_CONTEXT, (pub) => {
      this.#publishing = pub;
      if (!pub) return;
      // Saved but not published edits, as Umbraco's own "Veröffentlicht (ausstehende Änderungen)" label computes them.
      this.observe(pub.publishedPendingChanges.variantsWithChanges, (list) => { this._pending = (list ?? []).length > 0; }, '_smokePending');
    });
  }

  async #approve() {
    if (!this.#publishing) return;
    this._busy = true;
    try {
      await this.#publishing.saveAndPublish();
    } catch {
      // Validation or server errors: Umbraco has already shown its own message.
    } finally {
      this._busy = false;
    }
  }

  async #hide() {
    const ws = this.#workspace;
    const unique = ws?.getUnique();
    if (!unique) return;
    try {
      await umbConfirmModal(this, {
        headline: 'Ausblenden?',
        content: 'Der Eintrag verschwindet von der Website (bis zu einer Minute Verzögerung). Gelöscht wird nichts; mit „Freigeben" ist er wieder da.',
        confirmLabel: 'Ausblenden',
        cancelLabel: 'Abbrechen',
        color: 'danger',
      });
    } catch {
      return; // Abbrechen
    }
    // Same guard as the workspace's unpublish: the reload below replaces unsaved edits, so ask first.
    if (ws.getHasUnpersistedChanges()) {
      try { await umbOpenModal(this, UMB_DISCARD_CHANGES_MODAL); } catch { return; }
    }
    this._busy = true;
    try {
      const { error } = await new UmbDocumentPublishingRepository(this).unpublish(unique, [UmbVariantId.CreateInvariant()]);
      if (error) return; // Umbraco's request layer has shown the error (e.g. no publish permission).
      const notify = await this.getContext(UMB_NOTIFICATION_CONTEXT);
      notify?.peek('positive', { data: { message: this.localize.string('#speechBubbles_editContentUnpublishedHeader') } });
      await ws.reload();
      const events = await this.getContext(UMB_ACTION_EVENT_CONTEXT);
      events?.dispatchEvent(new UmbRequestReloadStructureForEntityEvent({ unique, entityType: ws.getEntityType() }));
    } catch {
      // Network failure: nothing changed on the server that the status would not show after the next load.
    } finally {
      this._busy = false;
    }
  }

  static styles = css`
    :host { display: block; color: var(--uui-color-text); }
    .status { margin: 0; font-weight: 700; line-height: 1.5; display: flex; align-items: center; gap: 8px; }
    .dot { flex: none; width: 10px; height: 10px; border-radius: 50%; background: var(--uui-color-border-emphasis); }
    .on .dot { background: var(--uui-color-positive); }
    .pending { margin: 4px 0 0; line-height: 1.5; }
    .actions { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 12px; }
    .hint { margin: 12px 0 0; color: var(--uui-color-text-alt); line-height: 1.5; }
  `;

  render() {
    const showApprove = !this._published || this._pending;
    const disabled = this._busy || this.readonly;
    return html`
      <div role="status">
        <p class="status ${this._published ? 'on' : ''}"><span class="dot" aria-hidden="true"></span>${this._published
          ? 'Öffentlich – auf der Website sichtbar.'
          : 'Nicht öffentlich – auf der Website nicht sichtbar.'}</p>
        ${this._published && this._pending ? html`<p class="pending">Es gibt Änderungen, die noch nicht online sind.</p>` : nothing}
      </div>
      <div class="actions">
        ${showApprove ? html`<uui-button look="primary" label="Freigeben" ?disabled=${disabled} @click=${() => this.#approve()}></uui-button>` : nothing}
        ${this._published ? html`<uui-button look="secondary" label="Ausblenden" ?disabled=${disabled} @click=${() => this.#hide()}></uui-button>` : nothing}
      </div>
      ${this._isLocation ? html`<p class="hint">Automaten an diesem Standort werden einzeln freigegeben.</p>` : nothing}
    `;
  }
}

if (!customElements.get('smoke-approval')) {
  customElements.define('smoke-approval', SmokeApprovalElement);
}
