// German UI copy that is not editor text (docs/PLAN.md §6, "Rebuild: where each string lives"):
// aria labels, panel, search, geo, map, age gate, consent, stock, categories, footer links, …
// Keys as in §6, values verbatim; `{x}` placeholders are filled with `fill()`. A new string is the
// PM's to add to §6 first. Editor texts (hero, slider, USP, carousel titles, section heads, footer
// claim, legal pages) come from Umbraco instead (§5.1).
export const strings = {
  // §6 html title / meta description: the head defaults live in nuxt.config.ts (fallback when
  // the `home` node is unavailable).
  'skipLink': 'Zum Inhalt springen',
  'header.logo.alt': 'Smoke MKK',
  'header.home': 'Home',
  'header.contact': 'Kontakt',
  'header.instagram': 'Instagram',
  'header.locations': 'Standorte',
  'slider.prev': 'Vorheriges Produkt',
  'slider.next': 'Nächstes Produkt',
  'inside.photoAlt': 'Automat mit verdecktem Inhalt und einem leuchtenden Fragezeichen',
  'machines.alt': 'Der {farbe} Automat',
  'machines.prev': 'Vorheriger Automat',
  'machines.next': 'Nächster Automat',
  'machines.status': '{i} von {n}: {title}',
  'footer.emailPrefix': 'E-Mail:', // §6 footer.email: the prefix; the address is settings.contactEmail
  'footer.decor.left': 'Snacks, Drinks & More',
  'footer.decor.right': '24/7 Premium Stuff',
  'footer.imprint': 'Impressum',
  'footer.privacy': 'Datenschutz',
  'footer.consent': 'Cookie-Einstellungen',
  'panel.title': 'Alle {n} Standorte',
  'panel.titleLoading': 'Alle Standorte', // §6 panel.title until the list has loaded
  'panel.empty': 'Such dir einen Automaten aus. Hier steht dann, was drin ist.',
  'panel.noStock': 'Für diesen Automaten ist noch kein Bestand hinterlegt.',
  'panel.error': "Der Bestand lädt gerade nicht. Versuch's gleich noch mal.",
  'panel.updatedAt': 'Stand: {datetime}',
  'panel.stale': 'Bestand derzeit unbekannt',
  'panel.summary': '{n} Produkte im Automaten',
  'panel.summaryOne': '1 Produkt im Automaten',
  'panel.route': 'Route',
  'panel.machinePicker': 'Welcher Automat?',
  'panel.machineFallback': 'Automat {n}',
  'panel.photoAlt': 'Foto vom Automaten {label} in {place}',
  'panel.photoAltNoLabel': 'Foto vom Automaten in {place}',
  'panel.back': 'Alle Automaten',
  'panel.search.label': 'Produkt in diesem Automaten',
  'panel.search.placeholder': 'z. B. Red Bull',
  'panel.search.noResults': 'Nichts gefunden. Probier einen anderen Begriff.',
  'panel.chips.label': 'Kategorie', // R2: group label of the category chips (B9)
  'panel.chips.all': 'Alle',
  'location.machineCount': '{n} Automaten',
  'location.photoAlt': 'Foto vom Standort {place}',
  // §6 "New for R2": access line (ST8). access.other is the editor's text as is, so it has no key.
  'access.label': 'Zugang', // visually hidden prefix for screen readers
  'access.always': 'Rund um die Uhr geöffnet',
  'access.openingHours': 'Zu den Öffnungszeiten von {text}',
  'access.openingHoursNoText': 'Zu den Öffnungszeiten des Geschäfts', // §6 access.openingHours without text
  'item.selection': 'Nr. {list}', // list joined with ", "
  'item.selection.label': 'Wahlnummer am Automaten',
  'banner.label': 'Aktion', // R3: aria-label of the A3 banner region
  'search.label': 'PLZ, Ort oder Produkt',
  'search.placeholder': 'z. B. 63607, Wächtersbach oder Elfbar',
  'search.noResults': 'Da steht noch keiner. Schau auf der Karte, welcher Automat am nächsten ist.',
  'search.count': '{n} Standorte',
  'search.countOne': '1 Standort',
  'stock.available': 'verfügbar',
  'stock.low': 'nur noch wenige',
  'stock.soldOut': 'ausverkauft',
  'category.Vape': 'Vapes',
  'category.Tobacco': 'Tabak',
  'category.Accessory': 'Rauchzubehör',
  'category.Drink': 'Drinks',
  'category.Snack': 'Snacks',
  'category.Other': 'Sonstiges',
  'geo.nearest': 'Am nächsten',
  'geo.you': 'Dein Standort',
  'geo.distance': '{km} km',
  'geo.locating': 'Standort wird ermittelt …',
  'geo.unavailable': 'Kein Standort freigegeben. Such per PLZ oder Ort.',
  'geo.blocked': 'Standort ist im Browser blockiert. Erlaub ihn über das Symbol links neben der Webadresse.',
  'geo.retry': 'Nochmal versuchen',
  'map.loadError': 'Die Standorte konnten nicht geladen werden.',
  'map.cluster': '{n} Standorte',
  'map.clusterCount': '{n}x',
  'map.skip': 'Karte überspringen',
  'age.title': 'Bist du 18 oder älter?',
  'age.body': "Hier geht's auch um Vapes und Tabak. Die gibt's erst ab 18.",
  'age.yes': 'Ja, ich bin 18+',
  'age.no': 'Nein, noch nicht',
  'age.denied': 'Dann ist die Seite noch nichts für dich.',
  'consent.title': 'Statistik erlauben?',
  'consent.body':
    'Wir würden gern mit Google Analytics zählen, wie unsere Seite genutzt wird. Das passiert nur, wenn du zustimmst – ohne Zustimmung lädt die Seite nichts von Google. Du kannst deine Wahl jederzeit unten unter „Cookie-Einstellungen“ ändern.',
  'consent.details.summary': 'Details',
  'consent.details.ga':
    'Google Analytics 4 der Google Ireland Ltd.: zählt Seitenaufrufe, Suchen (nur die Zahl der Treffer, nie dein Suchbegriff) und welche Standorte geöffnet werden. Dafür werden Cookies (_ga) für bis zu 12 Monate gespeichert. Daten können in die USA übermittelt werden.',
  'consent.accept': 'Alle akzeptieren',
  'consent.necessary': 'Nur notwendige',
  'notFound.title': "Diese Seite gibt's nicht.",
  'notFound.link': 'Zur Startseite',
  'error.title': "Da ist gerade etwas schiefgelaufen. Versuch's gleich noch mal.", // every status but 404 (R-F2)
} as const

// §6 machines.alt: {farbe} per carousel colour key (§5.1 machineSlide.color).
export const machineColourWord: Record<string, string> = {
  bunt: 'bunte',
  gruen: 'grüne',
  pink: 'pinke',
  blau: 'blaue',
  gelb: 'gelbe',
}

export const fill = (template: string, vars: Record<string, string | number>) =>
  template.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k]) : m))
