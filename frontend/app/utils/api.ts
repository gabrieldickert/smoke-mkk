// Types mirror docs/PLAN.md §5 with the §5.2 (R2), §5.3 (R3) and §5.4 (R4) changes verbatim. Do not add fields
// here; the contract is the PM's.

export type Category = "Vape" | "Tobacco" | "Accessory" | "Drink" | "Snack" | "Other";   // Other since B7: no keyword matched

export type AccessKind = "Always" | "OpeningHours" | "Other";
export interface Access { kind: AccessKind; text: string | null }   // ST8

export interface Location {   // one map marker (B5)
  id: number;
  slug: string;
  name: string;
  street: string;
  postalCode: string;
  city: string;
  lat: number;
  lng: number;
  googleMapsUrl: string | null;
  machines: Machine[];   // active machines only, never empty; sorted by label, then id
  note: string | null;        // ST4 "Hinweis zum Aufstellort", plain text, may contain line breaks
  access: Access | null;      // ST8; null when the editor chose nothing
  photoUrl: string | null;    // ST6 site photo: ready-to-use URL built by the server (≤ 960 px wide, WebP), site-relative (/media/…)
  openingHours: OpeningHoursRow[] | null;   // §5.15: null when empty; rows in editor order
}

export type Weekday = "Mon" | "Tue" | "Wed" | "Thu" | "Fri" | "Sat" | "Sun";
export interface OpeningHoursRow { days: Weekday[]; from: string; to: string }   // §5.15: days in week order; HH:mm; to < from = past midnight

export interface Machine {    // one vending machine; the id the inventory routes take
  id: number;
  label: string;         // "" when it is the only machine at its location, else e.g. "Grün", "Driving Range"
  pictureUrl: string | null;   // prefers the editor's uploaded photo (server-built URL, ≤ 960 px, WebP) over the Vendon URL text field; null for most machines
}

export type Availability = "Available" | "Low" | "SoldOut" | "Unknown";   // B12 traffic light, §4.2; never a count. Unknown: B13, list older than VENDON_STALE_MINUTES

export interface CategoryInfo { key: Category; name: string }   // name = the category node's name (editor's display name, B9)

export interface InventoryItem {   // one Vendon stock item on this machine (B7)
  productKey: string;    // NF6: the folded cleaned name (§4.2 Fold) — stable, unique within the list, no Vendon id leaves the server
  name: string;                       // product.displayName when set, else the cleaned Vendon name
  category: Category;                 // product.category (editor's choice; seeded by the keyword rule, B9)
  availability: Availability | null;  // null when the category's L5 showAvailability is off
  priceCents: number | null;          // null when Vendon has no price (B6) or L5 showPrice is off
  selections: number[];               // [] when L5 showSelection is off
  imageUrl: string | null;            // B8: product.image as a 400x400 WebP crop (server-built, site-relative /media/...); null when none or L5 showImage is off
}

export interface SearchProduct { name: string; category: Category; priceCents: number | null; availability: Availability | null; imageUrl: string | null }   // category added after R-F3 (PM 2026-12-07) so search rows show the right pictogram; backend in R-B4, frontend in R-F4
export interface SearchHit {  // B10: now with traffic light and price, sold-out included
  machineId: number;
  products: SearchProduct[];  // matches, sorted Available, Low, Unknown, SoldOut, then name; at most 5; Unknown when that machine's list is stale (same rule as the inventory route)
}

export interface Inventory {
  machineId: number;
  updatedAt: string | null;   // when the poller fetched this list from Vendon (B8); null when no items
  items: InventoryItem[];     // sorted by category order (category nodes' sort order in the backoffice), then name
  categories: CategoryInfo[]; // chips (B9): the categories present in items whose L5 showFilter is on, in category order
}

// docs/PLAN.md §4.3 "Rebuild": relative /api/... in the browser (Nitro forwards it to Umbraco,
// server/middleware/proxy.ts); during SSR straight to runtimeConfig.umbracoUrl, with a 5 s cap so
// a hanging backend cannot hold the page (it renders the §6 map.loadError state instead).
async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const url = import.meta.server ? `${useRuntimeConfig().umbracoUrl}${path}` : path;
  const res = await fetch(url, {
    signal: signal ?? (import.meta.server ? AbortSignal.timeout(5000) : undefined),
    headers: { Accept: "application/json" },
  });
  if (!res.ok) throw new Error(`${res.status} ${path}`);
  return res.json() as Promise<T>;
}

export const fetchLocations = (signal?: AbortSignal) =>
  getJson<Location[]>("/api/locations", signal);

export const fetchInventory = (machineId: number, signal?: AbortSignal) =>
  getJson<Inventory>(`/api/machines/${machineId}/inventory`, signal);

export const fetchSearch = (q: string, signal?: AbortSignal) =>
  getJson<SearchHit[]>(`/api/search?q=${encodeURIComponent(q)}`, signal);

// docs/PLAN.md §6 "location display name": the name without its leading "SMOKE " (the header
// carries the brand), wherever a location is named in the UI.
export const placeName = (l: Pick<Location, "name">) => l.name.replace(/^SMOKE\s+/i, "");

// §5.4 (R4): forms, verbatim. Every POST body also carries `token` and `website` (FormBody).
export type FormKind = "partner" | "wholesale" | "contact" | "application";

export interface FormToken { token: string }   // signed issue time (K8); valid 3 s … 24 h after issue

// POST bodies (JSON only, ≤ 32 KB). Every body also carries `token: string` and `website: string` (honeypot, must be "").
// Max lengths: names/company/phone 100, email 254, address 200, free text 2000. `*` = required (server-side); everything else optional ("" or absent).
export interface PartnerForm {      // K1
  company: string;  /* * */      contactName: string; /* * */
  siteAddress: string; /* * */   siteType: "petrol" | "kiosk" | "gastro" | "leisure" | "office" | "other"; /* * */
  siteTypeOther: string;         // * when siteType = "other"
  email: string; /* * */         phone: string; message: string;
}
export interface WholesaleForm {    // K2
  customerType: "business" | "private"; /* * */
  company: string;               // * when customerType = "business"
  products: string; /* * (products and quantities, free text) */
  email: string; /* * */         phone: string; message: string;
}
export interface ContactForm {      // K3
  topic: "general" | "fault" | "other"; /* * */
  name: string; /* * */          email: string; /* * */  phone: string;
  message: string; /* * */       // the description for a fault
  // only for topic = "fault", then * except amount:
  locationId: number | null;     machineNumber: number | null;
  occurredAt: string | null;     // "YYYY-MM-DDTHH:mm" local time from <input type="datetime-local">
  amountEuro: string;            // "2,50" — free text, ≤ 10 chars, digits and one , or .
}
export interface ApplicationForm {  // K4
  name: string; /* * */          email: string; phone: string;   // at least one of email / phone *
  jobId: string; /* * — key (GUID) of a published, active job */
  message: string;
}

export interface FaultLocation { id: number; name: string; machines: { number: number; label: string }[] }   // K3 select lists

export type FormBody = (PartnerForm | WholesaleForm | ContactForm | ApplicationForm) & { token: string; website: string };

// Browser only (the forms are client interactions; SSR never calls these).
export const fetchFormToken = () => getJson<FormToken>("/api/forms/token");

export const fetchFaultLocations = () => getJson<FaultLocation[]>("/api/forms/fault-locations");

// POST /api/forms/{kind}: 204 on success. A 400 may carry ValidationProblemDetails `errors` keyed by
// field (camelCase); a 400 without them is a bad/expired/too-fast token or a filled honeypot. The
// frontend shows §6 copy only, never the server's messages. A network failure throws.
export async function postForm(kind: FormKind, body: FormBody): Promise<{ status: number; errors: Record<string, string[]> | null }> {
  const res = await fetch(`/api/forms/${kind}`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  let errors: Record<string, string[]> | null = null;
  if (res.status === 400) {
    const problem = (await res.json().catch(() => null)) as { errors?: unknown } | null;
    if (problem?.errors && typeof problem.errors === "object" && Object.keys(problem.errors).length)
      errors = problem.errors as Record<string, string[]>;
  }
  return { status: res.status, errors };
}

// §5.17 B12 (R-F16): product wishes, verbatim. Browser only, like the forms (SSR reads the list
// through getJson above).
export interface ProductWish { key: string; name: string }   // published wishes only, alphabetical (de), no counts

export interface ProductWishBody { name: string; website: string; token: string }   // name ≤ 100, required; website = honeypot ""; token from GET /api/forms/token

export const fetchProductWishes = (signal?: AbortSignal) =>
  getJson<ProductWish[]>("/api/product-wishes", signal);

// POST /api/product-wishes: 204 (created unpublished) · 400 ValidationProblem { errors: { name: ["required" | "tooLong"] } }
// (or without errors: bad token / honeypot) · 429. A network failure throws.
export async function postProductWish(body: ProductWishBody): Promise<{ status: number; errors: Record<string, string[]> | null }> {
  const res = await fetch("/api/product-wishes", {
    method: "POST",
    headers: { "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify(body),
  });
  let errors: Record<string, string[]> | null = null;
  if (res.status === 400) {
    const problem = (await res.json().catch(() => null)) as { errors?: unknown } | null;
    if (problem?.errors && typeof problem.errors === "object" && Object.keys(problem.errors).length)
      errors = problem.errors as Record<string, string[]>;
  }
  return { status: res.status, errors };
}

// POST /api/product-wishes/{key}/vote: 204 · 409 this device already voted (HttpOnly cookie smk_vote) ·
// 404 unknown or unpublished wish · 429. A network failure throws.
export async function voteProductWish(key: string): Promise<number> {
  const res = await fetch(`/api/product-wishes/${encodeURIComponent(key)}/vote`, {
    method: "POST",
    headers: { Accept: "application/json" },
  });
  return res.status;
}
