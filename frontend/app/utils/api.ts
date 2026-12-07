// Types mirror docs/PLAN.md §5 verbatim. Do not add fields here; the contract is the PM's.

export type Category = "Vape" | "Tobacco" | "Accessory" | "Drink" | "Snack" | "Other";   // Other since B7: no keyword matched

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
}

export interface Machine {    // one vending machine; the id the inventory routes take
  id: number;
  label: string;         // "" when it is the only machine at its location, else e.g. "Grün", "Driving Range"
  pictureUrl: string | null;   // absolute URL of a photo of this machine (B6); null for most machines
}

export type Availability = "Available" | "Low" | "SoldOut" | "Unknown";   // B12 traffic light, §4.2; never a count. Unknown: B13, list older than VENDON_STALE_MINUTES

export interface InventoryItem {   // one Vendon stock item on this machine (B7); no images
  productId: number;     // Vendon stock_id
  name: string;          // Vendon name without the "SM:" prefix
  category: Category;    // keyword rule, §4.2
  availability: Availability;   // B12: replaces quantity; stock counts never reach the browser
  priceCents: number;    // >= 0, lowest slot price
}

export interface SearchHit {   // B9: a machine whose current stock matches a product search
  machineId: number;
  products: string[];    // matching in-stock product names, sorted, at most 5
}

export interface Inventory {
  machineId: number;
  updatedAt: string | null;   // when the poller fetched this list from Vendon (B8); null when no items
  items: InventoryItem[];     // sorted by category (Vape, Tobacco, Accessory, Drink, Snack, Other), then name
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
