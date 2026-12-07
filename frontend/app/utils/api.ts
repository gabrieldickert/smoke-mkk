// Types mirror docs/PLAN.md §5 with the §5.2 (R2) and §5.3 (R3) changes verbatim. Do not add fields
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
}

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

export interface SearchProduct { name: string; priceCents: number | null; availability: Availability | null; imageUrl: string | null }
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
