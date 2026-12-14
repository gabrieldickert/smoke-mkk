// German UI copy that is not editor text (docs/PLAN.md §6, "Rebuild: where each string lives"):
// aria labels, panel, search, geo, map, age gate, consent, stock, categories, footer links, …
// Keys as in §6, values verbatim; `{x}` placeholders are filled with `fill()`. A new string is the
// PM's to add to §6 first. Editor texts (hero, slider, USP, carousel titles, section heads, footer
// claim, legal pages) come from Umbraco instead (§5.1).
export const strings = {
  // §6 html title: the head default (nuxt.config.ts imports it) and, per §5.6, the hidden <h1> when
  // the hero is off and `home` has no metaTitle. The meta description default lives in nuxt.config.ts.
  'html.title': 'Smoke MKK - Vapes, Drinks, Snacks & More!',
  'skipLink': 'Zum Inhalt springen',
  'header.logo.alt': 'Smoke MKK',
  'header.home': 'Home',
  'header.contact': 'Kontakt',
  'header.instagram': 'Instagram',
  'header.tiktok': 'TikTok',
  'header.locations': 'Standorte',
  'header.menu': 'Menü', // §5.10 (R-F8): aria-label of the small-screen menu button for the editor header links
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
  'panel.searchAll': '„{q}“ in allen Automaten suchen', // R-F13 B10: the filter's no-results action
  'panel.chips.label': 'Kategorie', // R2: group label of the category chips (B9)
  'panel.chips.all': 'Alle',
  'location.machineCount': '{n} Automaten',
  'location.photoAlt': 'Foto vom Standort {place}',
  // §6 "New for R2": access line (ST8). access.other is the editor's text as is, so it has no key.
  'access.label': 'Zugang', // visually hidden prefix for screen readers
  'access.always': 'Rund um die Uhr geöffnet',
  'access.openingHours': 'Zu den Öffnungszeiten von {text}',
  'access.openingHoursNoText': 'Zu den Öffnungszeiten des Geschäfts', // §6 access.openingHours without text
  // §5.15 (R-F15): opening-hours table in the location details. Day names: §5.15 "Mo Di Mi Do Fr Sa So".
  'hours.title': 'Öffnungszeiten',
  'hours.openNow': 'Jetzt geöffnet',
  'hours.closedNow': 'Jetzt geschlossen',
  'hours.closed': '{days} geschlossen',
  'hours.range': '{from}–{to} Uhr',
  'hours.day.Mon': 'Mo',
  'hours.day.Tue': 'Di',
  'hours.day.Wed': 'Mi',
  'hours.day.Thu': 'Do',
  'hours.day.Fri': 'Fr',
  'hours.day.Sat': 'Sa',
  'hours.day.Sun': 'So',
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
  'finder.tab.map': 'Karte', // §5.17 ST2/NF1 (R-F16): the mobile Karte | Liste switch
  'finder.tab.list': 'Liste',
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
  // §6 "Consent copy for custom code" (R-F12): picked by what is configured (ConsentBanner.vue).
  'consent.title.custom': 'Tracking erlauben?',
  'consent.body.custom':
    'Wir würden gern Dienste von Drittanbietern einbinden, die messen, wie unsere Seite genutzt wird, oder Werbung auswerten. Das passiert nur, wenn du zustimmst – ohne Zustimmung lädt die Seite nichts davon. Du kannst deine Wahl jederzeit unten unter „Cookie-Einstellungen“ ändern.',
  'consent.body.both':
    'Wir würden gern mit Google Analytics und weiteren Diensten von Drittanbietern messen, wie unsere Seite genutzt wird. Das passiert nur, wenn du zustimmst – ohne Zustimmung lädt die Seite nichts davon. Du kannst deine Wahl jederzeit unten unter „Cookie-Einstellungen“ ändern.',
  'consent.details.custom':
    'Weitere Dienste von Drittanbietern, die wir einbinden (z. B. Statistik- oder Werbe-Pixel). Sie können Cookies setzen und Daten auch außerhalb der EU verarbeiten. Welche Dienste das sind, steht in der Datenschutzerklärung.',
  'consent.accept': 'Alle akzeptieren',
  'consent.necessary': 'Nur notwendige',
  'notFound.title': "Diese Seite gibt's nicht.",
  'notFound.link': 'Zur Startseite',
  'error.title': "Da ist gerade etwas schiefgelaufen. Versuch's gleich noch mal.", // every status but 404 (R-F2)

  // §6 "New for R4" (forms, R-F4). header.contact → /kontakt. The R4 footer links to the form pages are
  // editor links since §5.10 (settings.footerLinks), so their footer.* keys are gone.
  'jobs.empty': 'Gerade ist keine Stelle offen. Eine Initiativbewerbung kannst du uns trotzdem schicken.',
  // Field labels (§6 R4 "Field labels", also the `Feld:` labels in the backend's mail). §6 names no
  // keys for them; `field.*` is the frontend's key naming, the texts are verbatim.
  'field.company': 'Firma',
  'field.contactName': 'Ansprechpartner',
  'field.siteAddress': 'Adresse des möglichen Standorts',
  'field.siteType': 'Art des Standorts',
  'field.siteType.petrol': 'Tankstelle',
  'field.siteType.kiosk': 'Kiosk / Einzelhandel',
  'field.siteType.gastro': 'Gastronomie',
  'field.siteType.leisure': 'Freizeit / Sport',
  'field.siteType.office': 'Gewerbe / Büro',
  'field.siteType.other': 'Sonstiges',
  'field.siteTypeOther': 'Welche Art?',
  'field.email': 'E-Mail',
  'field.phone': 'Telefon',
  'field.message': 'Nachricht',
  'field.customerType': 'Kundentyp',
  'field.customerType.business': 'gewerblich',
  'field.customerType.private': 'privat',
  'field.companyName': 'Firmenname',
  'field.products': 'Produkte und Mengen',
  'field.topic': 'Anliegen',
  'field.topic.general': 'Allgemeine Frage',
  'field.topic.fault': 'Störung am Automaten',
  'field.topic.other': 'Sonstiges',
  'field.name': 'Name',
  'field.location': 'Standort',
  'field.machine': 'Automat',
  'field.machineOption': 'Automat {number}', // + " {label}" when the machine has one
  'field.occurredAt': 'Wann ist es passiert?',
  'field.amountEuro': 'Betrag in Euro',
  'field.faultMessage': 'Was ist passiert?', // message label for a fault
  'field.job': 'Stelle',
  'form.requiredMark': '*',
  'form.required': '* Pflichtfeld',
  'form.submit': 'Absenden',
  'form.sending': 'Wird gesendet …',
  'form.success.title': 'Danke, ist angekommen.',
  'form.success.body': 'Wir melden uns so schnell wie möglich.',
  'form.success.mail': 'Eine Bestätigung ist unterwegs an {email}.',
  'form.error.generic':
    "Das hat nicht geklappt. Versuch's bitte in ein paar Minuten noch mal oder schreib uns an {email}.",
  'form.error.rate': 'Das waren ein paar Anfragen zu viel. Bitte warte ein paar Minuten.',
  'form.error.required': 'Bitte ausfüllen.',
  'form.error.email': 'Bitte gib eine gültige E-Mail-Adresse an.',
  'form.error.contact': 'Bitte gib eine E-Mail-Adresse oder eine Telefonnummer an.',
  'form.error.tooLong': 'Bitte kürzer fassen (höchstens {max} Zeichen).',
  'form.error.amount': 'Bitte als Betrag angeben, z. B. 2,50.',
  'form.error.invalid': 'Bitte prüf diese Angabe noch mal.', // PM after R-B4: the server's `invalid` code
  // {Datenschutzerklärung} marks the link text (to /datenschutz).
  'form.privacy':
    'Wir nutzen deine Angaben nur, um deine Anfrage zu bearbeiten. Die Nachricht geht per E-Mail an uns und wird gelöscht, sobald sie erledigt ist und keine Aufbewahrungspflicht mehr besteht. Mehr in der {Datenschutzerklärung}.',
  // §5.17 K10 (R-F16): the deletion period, appended to the privacy line (application vs. the rest).
  'form.retention.application': 'Wir löschen deine Bewerbung spätestens 6 Monate nach Abschluss des Verfahrens.',
  'form.retention.default': 'Wir löschen deine Anfrage spätestens 12 Monate nach dem letzten Kontakt.',
  'form.wholesale.notice': 'Unverbindliche Anfrage – kein Kaufvertrag, keine Zahlung.',
  'form.application.notice':
    'Unterlagen wie einen Lebenslauf kannst du uns später per E-Mail schicken, wenn wir danach fragen.',
  'form.honeypot': 'Bitte leer lassen',
  'form.select.placeholder': 'Bitte wählen', // PM after R-F4: the empty first option of every select
  // PM after R-F4: <title> and og:title of every subpage (form pages, legal pages, 404/error); the
  // home page keeps the §6 site title.
  'title.page': '{heading} – Smoke MKK',
  // §5.6 (R-F6): the store finder always renders; without a homeLocationsSection block it uses these
  // §6 values (the seed of locationsTitle / locationsKicker / locationsLead).
  'section.locations': 'Find your spot',
  'section.locations.kicker': 'Entdecke unsere Automaten-Standorte',
  'section.locations.lead':
    'Such dir einen Automaten in deiner Nähe aus und schau, ob deine Lieblingssachen verfügbar sind!',
  // §5.17 B12 (R-F16): the product-wish section at the end of the home page. Errors reuse form.error.*.
  'wish.label': 'Dein Vorschlag',
  'wish.submit': 'Vorschlagen',
  'wish.success': 'Danke! Wir schauen uns deinen Vorschlag an.',
  'wish.vote': 'Will ich auch',
  'wish.voted': 'Gemerkt',
  // §6 Preview (R-F5): the fixed badge while unpublished content is shown, and its exit link.
  'preview.badge': 'Vorschau: Du siehst unveröffentlichte Inhalte.',
  'preview.exit': 'Vorschau beenden', // also the maintenance bar's exit link (§5.17 R-F19)
  // §5.17 maintenance mode (R-F19); the page text is settings.maintenanceText when set.
  'maintenance.title': 'Wir sind gleich wieder da',
  'maintenance.text': 'Wir arbeiten gerade an der Website. Schau bald wieder vorbei.',
  'maintenance.bar': 'Wartungsmodus aktiv – nur du siehst die Website.',
} as const

// Splits a §6 template around one `{…}` placeholder, so the part inside can be rendered as a link
// (form.privacy's {Datenschutzerklärung}, form.error.generic's {email}). No placeholder: all in `before`.
export function splitAt(template: string) {
  const m = /\{([^}]+)\}/.exec(template)
  if (!m) return { before: template, inner: '', after: '' }
  return { before: template.slice(0, m.index), inner: m[1] ?? '', after: template.slice(m.index + m[0].length) }
}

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
