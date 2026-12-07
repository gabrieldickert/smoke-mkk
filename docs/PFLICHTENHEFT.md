# Pflichtenheft Website www.smokemkk.de

| | |
|---|---|
| **Auftraggeber** | OMS GmbH (Marke Smoke MKK), Füllweinstraße 4, 63619 Bad Orb |
| **Auftragnehmer** | Gabriel Dickert, Berliner Straße 6, 63619 Bad Orb |
| **Grundlage** | Lastenheft „Website www.smokemkk.de“, Version 0.3 (Entwurf) vom 16.10.2026 |
| **Version** | 0.1 (Entwurf zur Abstimmung), 18.10.2026 |

| Version | Datum | Autor | Änderung |
|---|---|---|---|
| 0.1 | 18.10.2026 | Gabriel Dickert | Ersterstellung auf Basis Lastenheft v0.3 |

---

## Inhalt

- [1. Einleitung](#1-einleitung)
  - [1.1 Zweck](#11-zweck)
  - [1.2 Lesart](#12-lesart)
  - [1.3 Bezug zur Alpha-Version](#13-bezug-zur-alpha-version)
- [2. Lösungskonzept](#2-lösungskonzept)
  - [2.1 Architektur im Überblick](#21-architektur-im-überblick)
  - [2.2 Technologiewahl und Begründung](#22-technologiewahl-und-begründung)
  - [2.3 Datenhoheit und Datenfluss](#23-datenhoheit-und-datenfluss)
  - [2.4 Vorbereitung für den späteren Shop](#24-vorbereitung-für-den-späteren-shop)
- [3. Umsetzung der funktionalen Anforderungen](#3-umsetzung-der-funktionalen-anforderungen)
  - [3.1 Systemlandschaft und Schnittstellen (Lastenheft 3.1)](#31-systemlandschaft-und-schnittstellen-lastenheft-31)
  - [3.2 Standortfinder und Karte (ST1–ST8)](#32-standortfinder-und-karte-st1st8)
  - [3.3 Sortiment und Live-Bestand (B1–B12)](#33-sortiment-und-live-bestand-b1b12)
  - [3.4 Firmen-/B2B-Bereich und Formulare (K1–K11)](#34-firmen-b2b-bereich-und-formulare-k1k11)
  - [3.5 Inhaltspflege und Administration (A1–A6)](#35-inhaltspflege-und-administration-a1a6)
  - [3.6 Recht, Jugendschutz und Tracking (L1–L7)](#36-recht-jugendschutz-und-tracking-l1l7)
- [4. Nicht-funktionale Anforderungen (NF1–NF14)](#4-nicht-funktionale-anforderungen-nf1nf14)
- [5. Datenmodell](#5-datenmodell)
  - [5.1 Grundsatz](#51-grundsatz)
  - [5.2 Umbraco-Dokumenttypen](#52-umbraco-dokumenttypen)
  - [5.3 Eigene Tabellen](#53-eigene-tabellen)
- [6. Schnittstellen](#6-schnittstellen)
  - [6.1 Vendon Cloud API (eingehend, lesend)](#61-vendon-cloud-api-eingehend-lesend)
  - [6.2 Öffentliche API der Website (an den Browser und an Nuxt)](#62-öffentliche-api-der-website-an-den-browser-und-an-nuxt)
  - [6.3 E-Mail (ausgehend)](#63-e-mail-ausgehend)
  - [6.4 Google Analytics 4](#64-google-analytics-4)
- [7. Betrieb, Hosting, Wartung](#7-betrieb-hosting-wartung)
  - [7.1 Hosting](#71-hosting)
  - [7.2 Auslieferung](#72-auslieferung)
  - [7.3 Sicherung und Wiederherstellung](#73-sicherung-und-wiederherstellung)
  - [7.4 Monitoring und Alarmierung](#74-monitoring-und-alarmierung)
  - [7.5 Wartung](#75-wartung)
- [8. Abnahme und Testkonzept](#8-abnahme-und-testkonzept)
- [9. Aufwandsschätzung und Umsetzungsreihenfolge](#9-aufwandsschätzung-und-umsetzungsreihenfolge)
- [10. Annahmen und offene Punkte (PRÜFEN)](#10-annahmen-und-offene-punkte-prüfen)
- [11. Genehmigung](#11-genehmigung)
- [Anhang A: Begriffe](#anhang-a-begriffe)
- [Anhang B: Diensteverzeichnis (Entwurf, L7)](#anhang-b-diensteverzeichnis-entwurf-l7)

---

## 1. Einleitung

### 1.1 Zweck

Dieses Pflichtenheft beschreibt die Umsetzung der Anforderungen aus dem Lastenheft v0.3 der OMS GmbH. Es begründet die Technologiewahl (Lastenheft 1.1.1) und enthält die Aufwandsschätzung (Lastenheft 6). Nach Freigabe durch OMS ist es die Grundlage für Umsetzung und Abnahme.

### 1.2 Lesart

- Jede Anforderung des Lastenhefts wird unter ihrer Nummer (ST1, B2, K5, NF7 …) beantwortet. Die Prioritäten **Muss / Soll / Kann** werden unverändert übernommen.
- Jede Tabelle in Kapitel 3 und 4 nennt die Umsetzung und den Abnahmetest. Wo das Akzeptanzkriterium des Lastenhefts direkt prüfbar ist, wird es nicht wiederholt, sondern nur ergänzt.
- Abweichungen von einem Zielwert des Lastenhefts und Verbesserungsvorschläge sind als solche markiert (**Vorschlag:**).
- Punkte, die vor oder während der Umsetzung geklärt werden müssen, sind mit **PRÜFEN** markiert und in Kapitel 10 gesammelt.

### 1.3 Bezug zur Alpha-Version

Die unter https://31-70-83-196.sslip.io/ laufende Alpha (Vue 3, ASP.NET Core, PostgreSQL) hat den Standortfinder und die Vendon-Anbindung im Minutentakt bereits in Betrieb. Sie ist nicht Grundlage der neuen Website. Übernommen werden:

- der Vendon-Client inklusive der bekannten Eigenheiten der Schnittstelle (Kapitel 6.1),
- die Stammdaten der 24 Standorte und 39 Automaten,
- die Zuordnung von Produkten zu Kategorien über eine Schlüsselwortliste (Startwert, siehe B9),
- die Kartendarstellung mit Leaflet/OpenStreetMap, inklusive der Gruppierung dicht beieinanderliegender Standorte,
- die deutschen UI-Texte und der 18+-Dialog.

---

## 2. Lösungskonzept

### 2.1 Architektur im Überblick

```
Besucher (Smartphone / Desktop)
        │ HTTPS
        ▼
┌──────────────────────────────────────────────────────────────┐
│ Reverse Proxy (Caddy) · TLS · www-Umleitung · Security-Header │
└───────────────┬───────────────────────────┬──────────────────┘
                │ /                          │ /umbraco (nur Redaktion)
                ▼                            ▼
┌────────────────────────────┐   ┌──────────────────────────────────────┐
│ Frontend: Nuxt (Vue 3, TS) │   │ Backend: Umbraco CMS auf ASP.NET Core│
│ Server-Side-Rendering      │──▶│  • Backoffice (Admin, Rollen, 2FA,   │
│ Karte, Sortiment, Formulare│   │    Medien, Änderungsprotokoll)       │
└────────────────────────────┘   │  • Content Delivery API (Seiten)     │
                                 │  • Eigene Endpunkte /api/* (Standorte│
                                 │    Sortiment, Suche, Formulare,      │
                                 │    Produktwunsch, Health)            │
                                 │  • Hintergrunddienste: Vendon-Sync,  │
                                 │    Mail-Warteschlange, Löschläufe    │
                                 └──────┬───────────────┬───────────────┘
                                        │               │
                                        ▼               ▼
                                ┌──────────────┐  ┌───────────────┐
                                │ SQL Server   │  │ Vendon Cloud  │
                                │ (Umbraco +   │  │ REST-API      │
                                │ eigene       │  │ (nur lesend)  │
                                │ Tabellen)    │  └───────────────┘
                                └──────────────┘
Externe Dienste: SMTP-Relay (E-Mail) · Google Analytics 4 (nur nach Einwilligung) ·
OpenStreetMap-Kacheln · Externes Monitoring (Website und Vendon-Anbindung getrennt)
```

Die Website besteht aus zwei Prozessen (Nuxt, Umbraco) und einer Datenbank. Vendon-Sync, Formular-Endpunkte und Mail-Warteschlange laufen im Umbraco-Prozess als ASP.NET-Core-Dienste; ein dritter Prozess ist nicht nötig.

### 2.2 Technologiewahl und Begründung

| Schicht | Wahl | Begründung | Betrachtete Alternative |
|---|---|---|---|
| Frontend | **Nuxt 4** (Vue 3, TypeScript), Server-Side-Rendering | Google-Auffindbarkeit und LCP < 2,5 s (Ziele 2.2, NF9) verlangen serverseitig gerenderte Seiten; die Alpha ist eine reine Browser-Anwendung und erfüllt das nicht. Vue-Komponenten der Alpha (Karte, Sortiment, Dialoge) werden übernommen. | Umbraco-eigene Razor-Seiten mit eingebetteten Vue-Inseln: ein Prozess weniger, aber die interaktiven Teile (Karte, Live-Bestand, Suche, Formulare) überwiegen, und der Vue-Code der Alpha wäre nicht wiederverwendbar. |
| CMS / Admin | **Umbraco 17 LTS** (.NET 10, Open Source, MIT-Lizenz) | Deckt A1–A5 ohne Eigenentwicklung ab: Login, Benutzergruppen, Zwei-Faktor-Schnittstelle, Sperre nach Fehlanmeldungen, Medienverwaltung, zeitgesteuertes Veröffentlichen (A3), Änderungsprotokoll (A5), deutsche Oberfläche. LTS mit Sicherheitsupdates bis mindestens Ende 2028. | Eigenes Admin auf ASP.NET Identity: jedes der genannten Merkmale wäre Eigenentwicklung und dauerhaft zu warten. Strapi/Payload (Node): zweite Sprache im Backend, 2FA nur über Zusatzmodule. |
| Backend / API | **ASP.NET Core 10** (im Umbraco-Prozess) | Vorgabe des Auftragnehmers; Vendon-Client und Kategorieregel der Alpha sind bereits C#. | — |
| Datenbank | **SQL Server 2022 Express** | Umbraco unterstützt SQL Server und SQLite, nicht PostgreSQL. Express ist lizenzkostenfrei; das Limit von 10 GB je Datenbank reicht für diese Website aus. | SQLite (von Umbraco unterstützt): kein Datenbankdienst, Sicherung per Dateikopie. Zurückgestellt, weil Umbraco SQL Server für den Produktivbetrieb empfiehlt. Ein Wechsel ist vor Umsetzungsbeginn ohne Mehraufwand möglich. |
| Karte | **Leaflet 1.9 + OpenStreetMap** | Lastenheft 3.1; keine Kosten, keine Google-Einbindung vor dem Klick (ST4, L6). | — |
| Reverse Proxy | **Caddy 2** | Automatische Let's-Encrypt-Zertifikate, HTTP→HTTPS, www-Umleitung (NF4, NF8) in wenigen Zeilen Konfiguration. | nginx + certbot (Alpha): zwei Werkzeuge, manuelle Zertifikatsverlängerung. |
| E-Mail | **SMTP-Relay eines EU-Anbieters** über MailKit | SPF/DKIM/DMARC (NF8) setzt ein Sendesystem mit DKIM-Signatur voraus; ein Relay liefert das fertig. Anbieter: **PRÜFEN** (Kapitel 10). | Eigener Mailserver: Betriebsaufwand und Reputationsrisiko. |
| Analytics | **Google Analytics 4** | Vorgabe L4. Wird erst nach Einwilligung geladen (L3). | — |
| Betrieb | **Docker Compose** auf einem **Strato V-Server (Berlin)** | Ein Server, vier Container (caddy, web, api, db); die Alpha nutzt bereits Compose. Siehe Kapitel 7. | Azure (Region Germany West Central, App Service + Azure SQL): verwaltete Sicherungen, aber etwa das Drei- bis Fünffache an monatlichen Kosten. |

**Kein E-Commerce-System in diesem Pflichtenheft.** Der erste Technologie-Entwurf des Auftragnehmers sah nopCommerce vor. Das Lastenheft schließt den Online-Shop aus (Kapitel 5 Abgrenzung) und verlangt nur, dass er später ergänzt werden kann. Ein jetzt installiertes Shopsystem hätte einen zweiten Produktkatalog, eine zweite Admin-Oberfläche und laufende Updates ohne Nutzen. Was für den Shop vorbereitet wird, steht in Kapitel 2.4. Das Shopsystem (nopCommerce, Umbraco Commerce, Shopify oder anderes) wird im Lastenheft des Shops gewählt.

### 2.3 Datenhoheit und Datenfluss

1. Vendon ist die Quelle für Standorte, Automaten, Artikel, Preise, Wahlnummern, Bestände und Maximalfüllmengen. Die Website liest ausschließlich (Abgrenzung, NF5).
2. Ein Hintergrunddienst im Backend gleicht ab: Stammdaten (Standorte, Automaten) alle 15 Minuten, Bestände und Preise je Automat im Minutentakt (B4). Der aktuelle Bestand wird im Arbeitsspeicher gehalten; die Stammdaten werden als Umbraco-Inhalte angelegt (Kapitel 5).
3. Im Umbraco-Backoffice werden nur Ergänzungen gepflegt (Lastenheft 3.3 Quellenhoheit): Fotos, Hinweistexte, Zugangszeiten, Freigabe, Produktbilder, Ausblendung, Kategorienamen, Ampel-Schwelle. Der Sync überschreibt nie ein Feld, das der Redaktion gehört.
4. Die öffentliche API liefert an den Browser nur, was zur Anzeige nötig ist (NF6): Name, Kategorie, Preis, Wahlnummer, Bild, Ampelstufe. Stückzahlen, Maximalfüllmengen, Vendon-IDs und Einkaufspreise verlassen den Server nicht (B2).
5. Nuxt rendert die Seiten serverseitig aus Umbraco-Inhalten (Content Delivery API) und den /api-Daten; der Browser aktualisiert die Ampeln danach alle 60 Sekunden.

### 2.4 Vorbereitung für den späteren Shop

Für den späteren Shop gilt:

- Jedes Produkt hat einen eigenen Schlüssel der Website (Kapitel 5.2), unabhängig von Vendons Artikel-IDs. Ein Shop verknüpft seinen Katalog über diesen Schlüssel.
- Nuxt liest alle Daten über HTTP-APIs. Ein Shopsystem wird als weitere Datenquelle angebunden; CMS und Standortfinder bleiben unverändert.
- In dieser Phase gibt es keine Kundenkonten (Abgrenzung). Benutzerverwaltung, Zahlung und Altersverifikation für den Verkauf werden erst mit dem Shop gebaut.

---

## 3. Umsetzung der funktionalen Anforderungen

### 3.1 Systemlandschaft und Schnittstellen (Lastenheft 3.1)

| System | Umsetzung |
|---|---|
| Vendon Cloud | REST-API `https://cloud.vendon.net/rest/v1.9.0/`, Token-Authentifizierung mit einem **nur lesenden** API-Schlüssel (NF5), serverseitig. Details Kapitel 6.1. |
| E-Mail | Versand über SMTP-Relay von einer festen Absenderadresse `website@smokemkk.de` (**PRÜFEN**: Adresse) an `info@smokemkk.de`; Warteschlange mit Wiederholung (K5, K6). Keine Anhänge (K9). |
| Google Analytics 4 + Consent-Banner | Eigener Consent-Banner (kein Drittanbieter-Skript). GA4 wird ausschließlich nach Einwilligung geladen; Formular-Ereignisse ohne Inhalte (L3, L4). |
| Karten-/Routendienst | Leaflet mit OpenStreetMap-Kacheln; „In Google Maps öffnen“ als einfacher Link, der nur die Zieladresse enthält und erst beim Klick aufgerufen wird (ST4). |
| Social Media | Links zu Instagram und TikTok im Fußbereich jeder Seite (A6), ohne eingebettete Widgets (L6). |
| Online-Shop | Spätere Ausbaustufe, siehe Kapitel 2.4. |

### 3.2 Standortfinder und Karte (ST1–ST8)

| Nr. | Prio | Umsetzung | Abnahmetest (ergänzend zum Lastenheft) |
|---|---|---|---|
| ST1 | Muss | Leaflet-Karte mit einem Marker je **freigegebenem** Standort (Umbraco-Status „veröffentlicht“). Dicht beieinanderliegende Standorte (z. B. fünf in Bad Orb) werden bei kleinem Zoom gruppiert und beim Hineinzoomen getrennt. Klick auf Marker öffnet die Standortdetails. Marker sind per Tastatur erreichbar. | Ein in Umbraco nicht veröffentlichter Standort fehlt auf Karte, in Liste und in der API-Antwort. |
| ST2 | Muss | Standortliste unter/neben der Karte, auf dem Smartphone als eigener Reiter. Suchfeld filtert nach Ort, PLZ und Standortname; Umlaute und Groß-/Kleinschreibung werden normalisiert (Alpha-Regel). Die Liste ist vollständig ohne Karte bedienbar und wird serverseitig gerendert; sie ist die Textalternative zur Karte. | Eingabe „Orb“ und „63619“ liefern dieselben fünf Standorte; Liste bei deaktiviertem JavaScript vollständig. |
| ST3 | Soll | Schaltfläche „Automaten in meiner Nähe“. Erst nach Klick fragt der Browser den Gerätestandort ab (Geolocation API). Die Sortierung nach Luftlinie erfolgt im Browser; die Koordinate wird weder gespeichert noch an den Server oder Dritte gesendet. Ablehnung oder Fehler: Liste bleibt unsortiert mit Hinweis. | Netzwerkmitschnitt während der Nutzung enthält keine Koordinate; nach Neuladen ist keine Position gespeichert. |
| ST4 | Muss | Standortdetails zeigen Name, Adresse, Hinweis zum Aufstellort (Redaktionsfeld), Zugangszeiten (ST8), Foto (ST6), Automaten (ST5). Link „In Google Maps öffnen / Route“ ist ein reiner Hyperlink auf `https://www.google.com/maps/dir/?api=1&destination=<Adresse>`; kein Google-Skript, kein Vorab-Aufruf, keine Gerätekoordinate im Link. | Netzwerkmitschnitt vor dem Klick enthält keinen Aufruf an google.*; Link-Ziel enthält nur die Zieladresse. |
| ST5 | Muss | Ein Standort hat 1..n Automaten. Jeder Automat hat eine Bezeichnung (aus Vendon, z. B. „Blau“, „Pink“; redaktionell änderbar) und ein eigenes Sortiment mit eigener Ampel. In den Standortdetails wählt der Besucher den Automaten per Reiter; bei einem Automaten entfällt die Auswahl. | Langenselbold zeigt vier Reiter mit unterschiedlichen Sortimenten. |
| ST6 | Muss | Foto je Standort und je Automat als Umbraco-Medium (Upload durch Redaktion, automatische Verkleinerung auf Web-Größe, WebP). Ohne Foto wird ein neutraler Platzhalter in Smoke-MKK-CI angezeigt, kein Layoutsprung. Vorhandene Automatenfotos aus Vendon werden einmalig übernommen. | Standort ohne Foto und mit Foto sehen auf iOS und Android korrekt aus; Fotodatei > 5 MB wird beim Upload verkleinert. |
| ST7 | Muss | Der Stammdaten-Sync legt für jeden neuen Vendon-Standort und -Automaten einen Umbraco-Inhalt an, **unveröffentlicht**, und markiert ihn „Neu aus Vendon – wartet auf Freigabe“. Redaktion ergänzt Foto/Hinweis und veröffentlicht. Felder aus Vendon (Name, Adresse, Koordinaten, Automatennummer) sind im Backoffice schreibgeschützt und werden bei jedem Sync aktualisiert; Redaktionsfelder bleiben unberührt. Ausblenden = Veröffentlichung zurückziehen (sofort wirksam, Inhalt bleibt erhalten). In Vendon gelöschte Automaten werden markiert, nicht gelöscht. | Testautomat in Vendon anlegen → erscheint innerhalb 15 Minuten unveröffentlicht im Backoffice → nach Veröffentlichung auf der Website → nach Zurückziehen sofort weg. |
| ST8 | Muss | Redaktionsfeld „Zugangszeiten“ je Standort mit Auswahl: „24/7“, „zu den Öffnungszeiten von …“ (Freitext), „Sonstiges“ (Freitext). Anzeige in den Standortdetails mit Uhr-Symbol. | Alle drei Varianten werden korrekt angezeigt. |

### 3.3 Sortiment und Live-Bestand (B1–B12)

**Vorbehalt L5:** Die Darstellung von Produktgruppen (Name, Bild, Preis, Verfügbarkeit, Suche, Kategorie, Wahlnummer) wird je Produktgruppe über die rechtlich freigegebene Inhaltsmatrix gesteuert. Technisch ist das ein Schalter je Kategorie und Darstellungsart im Backoffice (Kapitel 5.2 „Kategorie“). Bis die Matrix vorliegt, sind alle Schalter für Vapes/Tabak/Rauchzubehör auf „nicht anzeigen“ gesetzt. **PRÜFEN**.

**Ampelregel (serverseitig, B2):** Für jedes sichtbare Produkt eines Automaten werden alle Schächte mit diesem Produkt zusammengefasst:

```
stock      = sum(amount)       over all slots of the product
capacity   = sum(amount_max)   over all slots of the product (valid values > 0 only)
threshold  = percent value from the backoffice (default 45)

stock == 0                            → sold_out   „ausverkauft“
capacity missing or invalid           → available  „verfügbar“       (low is never possible)
stock * 100 <= capacity * threshold   → low        „nur noch wenige“ (integer comparison; exactly 45 % → low)
otherwise (overstock included)        → available  „verfügbar“
last successful sync of the machine older than 30 min → unknown „Bestand derzeit unbekannt“
```

Die Testfälle des Lastenhefts (B2) sind als automatisierter Test im Backend hinterlegt und laufen bei jedem Build: Max 10/Bestand 4 → gelb, 0 → rot, 5 → grün; Max 20/Bestand 9 → gelb; zwei Schächte Max 10+10, Bestand 3+5 → gelb; Max fehlt → nur grün/rot.

| Nr. | Prio | Umsetzung | Abnahmetest (ergänzend) |
|---|---|---|---|
| B1 | Muss | Sortiment je Automat aus dem Vendon-Planogramm (`machine/{id}/products`, nur Zeilen vom Typ PRODUCT). Vendon-Buchungszeilen (Namen beginnend mit „Divers“, „Neues Produkt“) werden nie angezeigt. Identische Produkte in mehreren Schächten werden zu einer Zeile zusammengefasst. Sortierung: Kategorie, dann Name. | Planogramm eines Testautomaten in Vendon ändern → Website zeigt die Änderung innerhalb 5 Minuten. |
| B2 | Muss | Ampelregel oben. API liefert je Produkt nur `availability: available / low / sold_out / unknown`. Antworten der Sortiments- und Suchendpunkte tragen `Cache-Control: no-store`. Fehlermeldungen enthalten keine Mengen. | Prüfung der Netzwerkdaten (Browser-DevTools, Proxy) auf allen Seiten: keine Zahlen außer Preisen und Wahlnummern. |
| B3 | Muss | Feld „Ampel-Schwelle (%)“ auf dem Einstellungsknoten im Backoffice (Ganzzahl 1–99, Startwert 45). Wirkt mit dem nächsten API-Aufruf, spätestens nach 60 Sekunden. | Schwelle auf 80 setzen → Produkt mit 50 % Füllstand wird gelb. |
| B4 | Muss | Bestands-Sync alle 60 Sekunden je Automat (sequenziell, 39 Aufrufe je Durchlauf, Dauer 10–20 s, in der Alpha seit 08.10.2026 im Dauerbetrieb). Anzeige „Stand: hh:mm“ in deutscher Ortszeit (Europe/Berlin) je Automat, berechnet aus dem letzten **erfolgreichen** Abgleich. Browser aktualisiert alle 60 s ohne Neuladen. | Abverkauf am Testautomaten → innerhalb 5 Minuten sichtbar, Zeitstempel aktualisiert. |
| B5 | Muss | Fehlschlag eines Abrufs: letzter bekannter Stand bleibt, Fehler wird protokolliert (NF11), nächster Versuch beim nächsten Durchlauf. Ist der letzte Erfolg älter als 30 Minuten: Ampel wird durch „Bestand derzeit unbekannt“ ersetzt, Preise und Wahlnummern bleiben sichtbar, Seite bleibt voll nutzbar. Alarm: der Endpunkt `/health/vendon` meldet dann „unhealthy“; das externe Monitoring (NF10) alarmiert den Auftragnehmer per E-Mail und Push. Die Website selbst versendet keine Alarm-Mails. | Vendon-Schlüssel im Testsystem ungültig machen → nach 30 Minuten „unbekannt“, Alarm beim Auftragnehmer; Schlüssel zurück → Ampeln kehren innerhalb 2 Minuten zurück. |
| B6 | Muss | Preis = kleinster Preis der Schächte dieses Produkts im Planogramm (`selections[].price`), formatiert „2,50 €“. Kein Preis in Vendon → Produkt ohne Preisangabe (nicht 0,00 €). | Stichprobe 10 Produkte an 3 Automaten gegen Vendon. |
| B7 | Muss | Wahlnummer je Schacht aus dem Planogramm; bei mehreren Schächten alle Nummern („Nr. 12, 13“). Anzeige hervorgehoben neben dem Namen. Quelle: `selections[].selection` (Kapitel 6.1, geprüft). | Nummer auf Website = Nummer am Automaten (Vor-Ort-Test an 2 Standorten). |
| B8 | Muss | Produktbild als Umbraco-Medium am Produkt (Kapitel 5.2), zentral, gilt für alle Automaten. Ohne Bild: Kategorie-Piktogramm als Platzhalter, keine Layoutfehler. Bilder werden serverseitig auf 400×400 WebP skaliert. | Produkt mit/ohne Bild in Liste, Suche und Detail. |
| B9 | Muss | Kategorien: Vapes, Tabak, Rauchzubehör, Drinks, Snacks, Sonstiges. Zuordnung beim ersten Auftauchen eines Produkts per Schlüsselwortregel der Alpha (Startwert), danach **im Backoffice je Produkt änderbar**; die Redaktion korrigiert Fehlzuordnungen einmalig. Filter als Chips über dem Sortiment, Mehrfachauswahl, URL-Parameter (teilbar). Kategorien, die laut L5 nicht gezeigt werden dürfen, fehlen samt Filter. | Filter „Drinks“ zeigt nur Getränke; ein im Backoffice umkategorisiertes Produkt wechselt den Filter. |
| B10 | Muss | Produktsuche auf der Startseite und der Standortseite („Wo gibt es …?“). Serverseitig über den aktuellen Bestand aller Automaten, Umlaute normalisiert, ab 2 Zeichen. Ergebnis: Automaten mit Treffern, je Treffer Name, Preis, Ampel, Entfernung (falls ST3 aktiv). Ausgeblendete und laut L5 unzulässige Produkte werden nie gefunden. | Suche „Cola“ listet alle Automaten mit Cola-Produkten inkl. Ampel; Suche nach ausgeblendetem Produkt ergibt nichts. |
| B11 | Muss | Zwei Ebenen: (1) Schalter „Global ausgeblendet“ am Produkt. (2) Am Automaten zwei Listen: „Hier zusätzlich ausblenden“ und „Hier trotzdem anzeigen“. Regel: Automatenliste gewinnt, sonst gilt der globale Schalter. Die Entscheidung fällt im Backend vor der Antwort; ausgeblendete Produkte sind in keiner Antwort enthalten. | Produkt global ausblenden → an keinem Automaten; „hier trotzdem anzeigen“ an Automat 23 → nur dort sichtbar; alles zurücksetzen → Anzeige wie Vendon. |
| B12 | Muss | Bereich „Produktwunsch“ am Seitenende der Standort- und Sortimentsseiten. Formular: Vorschlag (max. 100 Zeichen, Pflicht), kein Login, kein weiteres Feld. Neue Vorschläge sind unveröffentlicht; die Redaktion gibt sie im Backoffice frei (oder löscht sie). Veröffentlichte Vorschläge werden alphabetisch angezeigt, **ohne Stimmzahl**; der Besucher kann je Vorschlag einmal abstimmen. Ranking nach Stimmen nur im Backoffice. Keine E-Mail je Vorschlag oder Stimme. Spamschutz wie K8. **Verfahren „eine Stimme je Gerät“:** Bei der ersten Stimme erzeugt der Server ein zufälliges Token (128 Bit, keine Ableitung aus Gerät, IP oder Browser) und setzt es als First-Party-Cookie `smk_vote` (HttpOnly, Secure, SameSite=Strict, 24 Monate). Gespeichert wird je Stimme nur (Vorschlag, SHA-256 des Tokens); IP-Adressen werden nicht gespeichert. Das Cookie dient ausschließlich der vom Besucher ausdrücklich angeforderten Funktion und fällt nach Einschätzung des Auftragnehmers unter § 25 Abs. 2 Nr. 2 TDDDG; Beschreibung in der Datenschutzerklärung. Rückfalloption, falls die Rechtsberatung widerspricht: Einwilligungshinweis direkt am Abstimmen-Button. **PRÜFEN**. Wer das Cookie löscht, kann erneut abstimmen; das wird in Kauf genommen. | Vorschlag einreichen → nicht sichtbar → Freigabe → sichtbar; zweite Stimme vom selben Browser wird abgelehnt; Netzwerkdaten enthalten keine Stimmzahlen; Backoffice zeigt Ranking. |

### 3.4 Firmen-/B2B-Bereich und Formulare (K1–K11)

Alle Formulare sind Nuxt-Seiten, die per `POST /api/forms/{kind}` an das Backend senden. Gemeinsam für alle: serverseitige Validierung der Pflichtfelder, Längenbegrenzung aller Felder, Datenschutzhinweis mit Link (K10), kein Datei-Upload (K9), Spamschutz (K8), Erfolgsmeldung und Fehlermeldungen in Deutsch. Die Feldlisten des Lastenhefts werden 1:1 übernommen; die Pflichtfeld-Kennzeichnung wird bei der Designfreigabe (NF2) mit OMS festgelegt.

| Nr. | Prio | Umsetzung | Abnahmetest (ergänzend) |
|---|---|---|---|
| K1 | Muss | Seite „Standortpartner werden“: Umbraco-Inhaltsseite (Vorteile, Ablauf, Beispiele, Fotos) + Formular (Firma, Ansprechpartner, Adresse des möglichen Standorts, Art des Standorts als Auswahl + Freitext, E-Mail, Telefon, Nachricht). | Absenden mit fehlendem Pflichtfeld → Feldfehler; vollständig → Mail bei info@. |
| K2 | Muss | Seite „Großhandel / Mengenanfragen“: Inhaltsseite + Formular (Kundentyp gewerblich/privat als Pflicht-Auswahl, Firmenname Pflicht bei gewerblich, Produkte/Mengen als Freitext, E-Mail, Telefon, Nachricht). Hinweis „Unverbindliche Anfrage – kein Kaufvertrag, keine Zahlung“ sichtbar über dem Absenden-Button und in der Bestätigung. | Wechsel gewerblich/privat ändert Pflichtfeld Firmenname. |
| K3 | Muss | Kontaktformular mit Anliegen-Auswahl: Allgemeine Frage, Störungsmeldung, Sonstiges. Bei Störung zusätzlich: Standort und Automat als abhängige Auswahllisten (aus der Standort-API, inklusive derzeit nicht veröffentlichter Automaten, damit auch ein ausgeblendeter Automat gemeldet werden kann), Datum/Uhrzeit, Betrag in Euro, Beschreibung. | Störungsmail enthält Standortname und Automatennummer aus der Auswahl. |
| K4 | Soll | Karriereseite: Stellenanzeigen als Umbraco-Inhalte (Titel, Ort, Umfang, Text, aktiv/inaktiv, optional zeitgesteuert). Bewerbungsformular (Name, E-Mail oder Telefon, gewünschte Stelle als Auswahl aus den aktiven Stellen, Nachricht) mit Hinweis, dass Unterlagen bei Bedarf per E-Mail nachgereicht werden können. | Stelle deaktivieren → verschwindet aus Seite und Auswahl. |
| K5 | Muss | Je Eingang K1–K4 eine E-Mail an `info@smokemkk.de`. Betreff: „{Anliegen} – {Firma oder Name}“, nur aus einer festen Vorlage zusammengesetzt, Zeilenumbrüche entfernt. Text: alle Felder als Liste „Feld: Wert“ (Textmail, keine HTML-Vorlage). Absender: feste Adresse der Domain; die Adresse des Ausfüllenden steht nur in `Reply-To`, nach Syntaxprüfung. Header werden nur aus validierten Feldern gebildet (Schutz gegen Header-Injection). | Eingabe von Zeilenumbrüchen und „Bcc:“ in Feldern erzeugt keine zusätzlichen Header. |
| K6 | Muss | Jeder Eingang wird **vor** der Erfolgsmeldung in die Tabelle `OutboundMail` geschrieben (Transaktion). Ein Hintergrunddienst versendet im 10-Sekunden-Takt, bei Fehler Wiederholung mit wachsendem Abstand (1, 5, 15, 60 Minuten, dann stündlich bis 48 h). Nach 48 h oder bei dauerhaftem Fehler: Status „fehlgeschlagen“, `/health` meldet „unhealthy“ → Alarm an den Auftragnehmer (NF10), der den Eingang manuell zustellt. Inhalt wird nach erfolgreichem Versand gelöscht; Metadaten (Art, Zeit, Status) bleiben 30 Tage. | SMTP-Relay im Testsystem blockieren → Formular meldet Erfolg, Mail bleibt in der Warteschlange, nach Freigabe des Relays wird sie zugestellt; keine Dublette. |
| K7 | Soll | Eingangsbestätigung an den Absender (Text aus dem Backoffice, je Formular), ohne Wiederholung der Eingaben außer Anliegen und Zeitpunkt, damit die Bestätigung nicht für Spam an fremde Adressen missbraucht werden kann. Nur wenn eine syntaktisch gültige E-Mail-Adresse angegeben wurde. | Absender erhält Bestätigung in Gmail/Outlook/GMX ohne Spam-Markierung. |
| K8 | Muss | (1) Honeypot-Feld, das Menschen nicht sehen; (2) Zeitstempel-Token: das Formular trägt ein signiertes Ausgabedatum, Absenden unter 3 Sekunden oder über 24 Stunden danach wird abgelehnt; (3) Ratenbegrenzung (ASP.NET Core Rate Limiter): je IP 5 Formulare je 10 Minuten, je Endpunkt 60 je Minute insgesamt. IP-Adressen werden dafür nur im Arbeitsspeicher und nur 10 Minuten gehalten. Kein Captcha, keine Drittanbieter-Anfrage. | Skript mit 50 Einsendungen in einer Minute → ab der 6. abgelehnt; normale Nutzung unbeeinträchtigt. |
| K9 | Muss | Kein Formular hat ein Upload-Feld; die API nimmt nur `application/json` mit Größenlimit 32 KB an. | Multipart-Anfrage an den Endpunkt wird mit 415 abgewiesen. |
| K10 | Muss | Nur die im Lastenheft genannten Felder; jedes Formular verlinkt die Datenschutzerklärung und nennt die Löschfrist. Die Website speichert Formularinhalte nur in der Mail-Warteschlange bis zur Zustellung (K6). Danach liegt der Eingang ausschließlich im Postfach `info@smokemkk.de`; die Löschung dort ist Aufgabe von OMS nach den Fristen in Kapitel 10 (**PRÜFEN**). | Datenbank nach erfolgreichem Versand enthält keinen Formularinhalt. |
| K11 | Kann | Nicht im Grundumfang. Option: Eingänge zusätzlich als Umbraco-Inhalte unter „Formulareingänge“ anlegen (nur für Administratoren sichtbar), nächtlicher Löschlauf nach Frist. Aufwand in Kapitel 9 separat. | — |

### 3.5 Inhaltspflege und Administration (A1–A6)

| Nr. | Prio | Umsetzung | Abnahmetest (ergänzend) |
|---|---|---|---|
| A1 | Muss | Umbraco-Backoffice unter `/umbraco`, deutsche Oberfläche, Login mit E-Mail und Passwort + 2FA (A4). Seiten werden als Inhaltsbaum gepflegt; Texte im Rich-Text-Editor mit eingeschränkter Formatierung (Überschriften, Absätze, Listen, Links, Bilder, Hervorhebung). | Redaktionsmitarbeiter ändert einen Startseitentext ohne Anleitung durch den Auftragnehmer (Abnahmetest mit OMS-Mitarbeitenden). |
| A2 | Muss | Alle genannten Inhalte sind Umbraco-Dokumenttypen oder Felder (Kapitel 5): Seitentexte und Bilder (Seite), Standort-Ergänzungen und Freigabe (Standort/Automat), Produktbilder und Ausblendung (Produkt), Anzeigenamen der Kategorien (Kategorie), Freigabe der Produktwünsche (Produktwunsch), Stellenanzeigen (Stelle), Ampel-Schwelle (Einstellungen). Keine Funktion erfordert Code-Änderungen. | Jede Position wird im Abnahmeprotokoll einzeln geändert und auf der Website geprüft. |
| A3 | Kann | Dokumenttyp „Aktionsbanner“ (Text, Link, Bild, Standortbezug optional) mit Umbracos eingebautem „Veröffentlichen am / Zurückziehen am“. Anzeige am Seitenkopf. Geringer Aufwand, daher **Vorschlag:** in den Grundumfang aufnehmen. | Banner mit Zeitraum in der Zukunft erscheint pünktlich und verschwindet pünktlich (Toleranz 1 Minute). |
| A4 | Muss | Personalisierte Umbraco-Benutzer. Gruppen: **Administrator** (alles, inkl. Benutzerverwaltung) und **Redakteur** (Inhalte, Medien, keine Benutzer, keine Einstellungen außer Ampel-Schwelle). 2FA per Authenticator-App (TOTP) über Umbracos 2FA-Schnittstelle, für alle Benutzer verpflichtend. Sperre nach 5 Fehlanmeldungen für 30 Minuten (Umbraco-Einstellung). Passwortregel: mindestens 12 Zeichen. Ausgeschiedene Nutzer werden deaktiviert (nicht gelöscht, wegen Protokoll A5). Login-Endpunkt zusätzlich ratenbegrenzt. | Redakteur sieht den Bereich „Benutzer“ nicht; 6. Fehlanmeldung wird gesperrt; Login ohne 2FA-Code unmöglich. |
| A5 | Soll | Umbracos eingebauter Audit-Trail: je Inhalt die Historie „wer, wann, was“ mit Versionen und Wiederherstellung; global der Audit-Log im Bereich „Einstellungen“. Keine Eigenentwicklung. | Änderung an einem Standorttext ist mit Benutzer und Zeit nachvollziehbar und zurückrollbar. |
| A6 | Muss | Instagram- und TikTok-Links im Fußbereich jedes Layouts, URLs im Einstellungsknoten pflegbar. Icons als lokale SVG. | Links auf allen Seitentypen vorhanden und korrekt. |

### 3.6 Recht, Jugendschutz und Tracking (L1–L7)

| Nr. | Prio | Umsetzung | Abnahmetest (ergänzend) |
|---|---|---|---|
| L1 | Muss | Seite „Impressum“ als Umbraco-Inhalt, Link im Fußbereich jedes Layouts und im 18+-Dialog. Text liefert OMS (**PRÜFEN**). | Von jeder Seite mit einem Klick erreichbar, auch bei geschlossenem Consent-Banner und offenem 18+-Dialog. |
| L2 | Muss | Seite „Datenschutz“ als Umbraco-Inhalt. Der Auftragnehmer liefert das technische Diensteverzeichnis (Anhang B) als Zuarbeit; den Text liefert OMS bzw. deren Rechtsberatung (Abgrenzung). **PRÜFEN**. | Jeder Dienst aus Anhang B ist im Text beschrieben. |
| L3 | Muss | Eigener Consent-Banner (Nuxt-Komponente, kein Drittanbieter): Schaltflächen „Alle akzeptieren“ und „Nur notwendige“ gleich groß, gleich gestaltet, gleich erreichbar; Details je Dienst aufklappbar; Widerruf jederzeit über Link „Cookie-Einstellungen“ im Fußbereich. Entscheidung im First-Party-Cookie `smk_consent` (12 Monate). Vor Einwilligung wird kein GA4-Skript geladen; nach Widerruf wird GA4 nicht mehr geladen und die GA-Cookies werden gelöscht. | Netzwerkmitschnitt vor Einwilligung: keine Anfrage an google*, googletagmanager*, google-analytics*; nach „Nur notwendige“ ebenfalls nicht; nach Widerruf keine weitere Messung. |
| L4 | Muss | GA4 per gtag.js, nur nach Einwilligung, Ereignis `form_submitted` mit Parameter `form` (partner, wholesale, contact, application, product_wish). Keine Formularinhalte, keine Kontaktdaten, keine User-ID. Google Signals aus, Datenaufbewahrung in GA4 auf 2 Monate. | Anfragen an GA im Netzwerkmitschnitt enthalten keine Feldinhalte; Berichte zeigen Absendungen je Formular. |
| L5 | Muss | **Inhaltsmatrix als Konfiguration:** je Kategorie Schalter für Name, Bild, Preis, Verfügbarkeit, Suche, Filter, Wahlnummer, Banner, Produktwunsch, strukturierte Daten; zusätzlich ein globaler Schalter „18+-Dialog beim ersten Besuch“. Alle Schalter wirken serverseitig (API liefert nicht, was nicht angezeigt werden darf) **und** in den Google-Metadaten (Title, Description, Open Graph, JSON-LD). Der 18+-Dialog ist ein natives `<dialog>`, blockiert bis zur Bestätigung, merkt sich die Antwort je Browser, bleibt auf Impressum/Datenschutz geschlossen. Die Umsetzung des Sortimentsbereichs für Vapes/Tabak/Rauchzubehör beginnt erst nach schriftlicher Freigabe der Matrix (**PRÜFEN**). | Je Seitenart (Startseite, Standort, Suche, Produkt, Banner) und die Metadaten werden gegen die freigegebene Matrix geprüft, Schalter einzeln getestet. |
| L6 | Muss | Schriften als lokale Dateien (WOFF2) im Frontend, kein Google-Fonts-Aufruf. Keine eingebetteten Social-Widgets, keine Video-Einbettungen. Kartenkacheln von OpenStreetMap (OSMF, Vereinigtes Königreich, Angemessenheitsbeschluss der EU); dabei wird die IP-Adresse an den Kachelserver übertragen. **Vorschlag:** Einbindung auf Basis berechtigten Interesses mit Beschreibung in der Datenschutzerklärung; falls die Rechtsberatung Einwilligung verlangt, wird die Karte als „Zwei-Klick-Karte“ ausgeliefert (Platzhalter mit Hinweis, Kacheln erst nach Klick; die Liste ST2 bleibt immer verfügbar). **PRÜFEN**. | Netzwerkmitschnitt ohne Einwilligung: nur eigene Domain und Kachelserver (sofern freigegeben), nichts weiter. |
| L7 | Muss | Diensteverzeichnis als Anhang B dieses Pflichtenhefts, wird vor Go-Live finalisiert und mit L2 und dem Consent-Banner abgeglichen; AV-Verträge: Hoster, SMTP-Relay, Monitoring-Anbieter, Google (GA4); Vertragsparteien in Kapitel 10. | Verzeichnis liegt vor; Banner-Dienste = Verzeichnis-Dienste = Datenschutztext. |

---

## 4. Nicht-funktionale Anforderungen (NF1–NF14)

| Nr. | Prio | Umsetzung / Zielwert | Nachweis |
|---|---|---|---|
| NF1 | Muss | Mobile-first-Design, Breakpoints 375 / 768 / 1280 px, Touch-Ziele ≥ 44 px, Karte und Liste auf dem Smartphone als Reiter. Testgeräte: iPhone (aktuelles iOS, Safari), Android (aktuelles Chrome), Desktop (Chrome, Firefox, Edge, Safari). | Testprotokoll je Gerät. |
| NF2 | Muss | Designphase vor Umsetzung: Moodboard und Klick-Dummy (Startseite, Standortseite mobil, Formular) auf Basis der CI-Unterlagen von OMS (**PRÜFEN**: Bereitstellung). Schriftliche Freigabe durch OMS ist Voraussetzung für den Beginn der Frontend-Umsetzung. | Freigabedokument. |
| NF3 | Muss | Strato V-Server mit Rechenzentrum in Berlin (Kapitel 7.1); Serverstandort und AVV mit Strato werden vor Go-Live dokumentiert. AVV zwischen OMS und Auftragnehmer liegt dem Wartungsvertrag bei. | Dokumentation Hosting + unterschriebene AVV. |
| NF4 | Muss | TLS über Let's Encrypt (automatische Erneuerung), HTTP→HTTPS, HSTS, Security-Header (CSP, X-Content-Type-Options, Referrer-Policy, Permissions-Policy). Betriebssystem mit automatischen Sicherheitsupdates; Container-Images werden monatlich und bei kritischen Lücken innerhalb 72 Stunden neu gebaut (Wartungsvertrag NF13). | SSL-Labs-Prüfung Note A; Header-Prüfung. |
| NF5 | Muss | Vendon-Schlüssel nur als Umgebungsvariable auf dem Server (Datei mit Rechten 600, nicht im Repository, nicht im Container-Image); nie in Logs, URLs oder Antworten; eigener Vendon-API-Zugang mit **Leserechten** (**PRÜFEN**: Vendon-Einstellung). | Repository-Suche, Log-Stichprobe, Netzwerkmitschnitt. |
| NF6 | Muss | Öffentliche API liefert nur Anzeigedaten (Kapitel 6.2). Keine Stückzahlen, Maximalfüllmengen, Einkaufspreise, Vendon-IDs. Produkte und Automaten werden über eigene Schlüssel adressiert. | Vollständiger Netzwerkmitschnitt eines Seitenbesuchs wird im Abnahmeprotokoll ausgewertet. |
| NF7 | Muss | Nächtliche Sicherung (03:00 Uhr) von Datenbank (SQL-Backup) und Medienordner, verschlüsselt, auf einen vom Server getrennten Speicher in Deutschland (Strato HiDrive oder Strato-Backup-Speicher, **PRÜFEN**), Aufbewahrung 30 Tage, Erfolg überwacht (fehlende Sicherung → Alarm). Wiederherstellungstest vor Go-Live und jährlich, protokolliert. Zielwerte des Lastenhefts (max. Datenverlust 24 h, Wiederherstellung 1 Arbeitstag) werden eingehalten. | Restore-Protokoll. |
| NF8 | Muss | Domain `smokemkk.de` → Umleitung auf `www.smokemkk.de` (301). Formular-Mails über das SMTP-Relay mit DKIM-Signatur; DNS: SPF, DKIM, DMARC (`p=quarantine`, Berichte an den Auftragnehmer). DNS-Einträge setzt OMS bzw. dessen Domain-Anbieter nach Vorlage des Auftragnehmers (**PRÜFEN**: Zugang zur DNS-Verwaltung). | Test-Mails an info@, Gmail, Outlook, GMX; Header zeigen SPF/DKIM/DMARC „pass“. |
| NF9 | Soll | SSR, lokale Schriften, Bilder in WebP mit Größenangaben, Kartenbibliothek erst nach dem ersten Inhalt geladen, HTTP-Caching für statische Dateien. Ziel: LCP < 2,5 s mobil (PageSpeed Insights) auf Start- und Standortseite. | PageSpeed-Bericht vor Go-Live. |
| NF10 | Soll | Externes Monitoring (EU-Anbieter, **PRÜFEN**) prüft alle 5 Minuten getrennt: `https://www.smokemkk.de/` (Website), `/health/vendon` (Vendon-Anbindung, „unhealthy“ wenn ein Automat > 30 min alt) und `/health` (Mail-Warteschlange, Datenbank). Alarm per E-Mail und Push nach 2 fehlgeschlagenen Prüfungen (≈ 10 min, also vor der 30-Minuten-Grenze des Lastenhefts). Verfügbarkeitsziel ≥ 99 % im Monatsmittel; Wartungsfenster 0–6 Uhr mit 48 h Ankündigung. Monatsbericht aus dem Monitoring. | Monitoring-Berichte. |
| NF11 | Soll | Strukturiertes Protokoll (Serilog, Datei mit Rotation, 30 Tage) mit je einer Zeile pro Vendon-Durchlauf und pro Fehler (Automat, Statuscode, Fehlertyp, ohne Schlüssel); automatische Wiederholung beim nächsten Durchlauf bzw. in der Mail-Warteschlange (K6). | Log-Einsicht im Abnahmetest B5/K6. |
| NF12 | Muss | Kurzanleitung (PDF, ca. 10 Seiten, deutsch, mit Screenshots): Login und 2FA, Seiten bearbeiten, Standort freigeben und ergänzen, Produktbild und Ausblendung, Produktwünsche freigeben, Stellen, Banner, Ampel-Schwelle. Zusätzlich eine 60-minütige Einweisung. | Anleitung liegt vor; Einweisung protokolliert. |
| NF13 | Muss | Wartungsvertrag (separates Dokument) mit: monatliche Updates, kritische Sicherheitsupdates ≤ 72 h, Sicherungen und Restore-Test, Monitoring und Alarmannahme, Reaktionszeiten (Vorschlag: Störung mit Ausfall 4 h werktags, sonstige 2 Werktage), Eskalation. | Unterschriebener Vertrag. |
| NF14 | Muss | Alle Besuchertexte, Fehlermeldungen, Formularprüfungen, E-Mails, Platzhalter, Alt-Texte und das Backoffice in Deutsch. Texte liegen in einer Sprachdatei des Frontends bzw. in Umbraco; keine hart kodierten englischen Reste. | Durchsicht aller Seiten und Fehlerzustände (ungültige Eingabe, Vendon-Ausfall, 404). |

---

## 5. Datenmodell

### 5.1 Grundsatz

**Sprache:** Alle technischen Bezeichner sind Englisch: Dokumenttyp-Aliasse, Feldnamen, Tabellen und Spalten, Endpunkte, JSON-Felder, Ereignisse, Konfiguration, Code und Repository. Deutsch sind ausschließlich die Beschriftungen, die Redaktion (Backoffice-Labels) und Besucher sehen. Die deutschen Namen in diesem Dokument sind die Beschriftungen; der Alias steht in Klammern.

Was die Redaktion pflegt, ist ein Umbraco-Inhalt (Dokumenttyp) oder ein Umbraco-Medium; eine eigene Admin-Oberfläche entfällt damit. Was die Website selbst erzeugt (Mail-Warteschlange, Stimmen, Sync-Protokoll), liegt in eigenen Tabellen derselben Datenbank. Bestände liegen nur im Arbeitsspeicher.

### 5.2 Umbraco-Dokumenttypen

| Dokumenttyp | Felder aus Vendon (schreibgeschützt, Sync) | Redaktionsfelder |
|---|---|---|
| **Einstellungen** (`settings`, 1×, Wurzel) | — | Ampel-Schwelle (%), Instagram-URL, TikTok-URL, 18+-Dialog an/aus, Bestätigungstexte je Formular, GA4-Mess-ID |
| **Seite** (`page`, beliebig) | — | Titel, SEO-Beschreibung, Rich-Text, Bilder, Bausteine (Textblock, Bildblock, Formular-Einbettung, Standortfinder-Einbettung) |
| **Standort** (`location`, 24+) | Vendon-Standort-ID, Name, Straße, PLZ, Ort, Koordinaten, Zustand (aktiv / in Vendon entfernt) | Anzeigename (optional, überschreibt Vendon), Hinweis zum Aufstellort, Zugangszeiten (Art + Text), Foto, Veröffentlicht (Umbraco-Status), Google-Maps-Link (optional, überschreibt die Adresssuche) |
| **Automat** (`machine`, 39+, Kind von Standort) | Vendon-Automaten-ID, Automatennummer (01–39), Bezeichnung aus Vendon, Zustand | Anzeige-Bezeichnung (optional), Foto, Hier zusätzlich ausblenden (Produkt-Mehrfachauswahl), Hier trotzdem anzeigen (Produkt-Mehrfachauswahl), Veröffentlicht |
| **Kategorie** (`category`, 6, fest) | Schlüssel (vape, tobacco, accessory, drink, snack, other) | Anzeigename, Reihenfolge, Piktogramm, Matrix-Schalter (L5): Name, Bild, Preis, Verfügbarkeit, Suche, Filter, Wahlnummer, Banner, Produktwunsch, Metadaten |
| **Produkt** (`product`, je im Planogramm vorkommendes Produkt, ca. 200–500) | Produktschlüssel (normalisierter Vendon-Name, siehe unten), zuletzt gesehener Vendon-Name, Liste der Vendon-Artikel-IDs, zuletzt gesehen am | Anzeigename (optional), Kategorie (Auswahl, vorbelegt per Schlüsselwortregel), Bild, Global ausgeblendet |
| **Produktwunsch** (`productWish`, beliebig) | — (vom Besucher erzeugt, unveröffentlicht) | Text (≤ 100 Zeichen), Veröffentlicht; Stimmenzahl (nur lesbar, aus Tabelle) |
| **Stelle** (`job`, beliebig) | — | Titel, Ort, Umfang, Text, aktiv, Veröffentlichen am / Zurückziehen am |
| **Aktionsbanner** (`banner`, Kann) | — | Text, Link, Bild, Standorte (optional), Veröffentlichen am / Zurückziehen am |

**Produktschlüssel.** Vendon führt dasselbe Produkt oft unter mehreren Artikel-IDs (festgestellt in der Alpha: z. B. zwei „Red Bull“-Artikel an einem Automaten). Deshalb ist der Schlüssel eines Produkts der **normalisierte Name** (Präfix „SM:“ entfernt, Leerzeichen zusammengefasst, Kleinschreibung, Umlaute ausgeschrieben). Ein Produkt-Inhalt entsteht automatisch beim ersten Auftauchen im Planogramm; Bild und Ausblendung gelten damit für alle Artikel-IDs dieses Namens. **Grenze:** benennt OMS ein Produkt in Vendon um, entsteht ein neues Produkt ohne Bild, das alte wird als „nicht mehr gesehen“ markiert; die Redaktion zieht das Bild einmalig um. Upgrade-Pfad, falls die Vendon-Artikel-IDs später bereinigt sind: Schlüssel auf Artikel-ID umstellen (eine Funktion, kein Datenverlust).

### 5.3 Eigene Tabellen

| Tabelle | Spalten | Zweck / Löschung |
|---|---|---|
| `OutboundMail` | Id, Kind, To, Subject, Body, ReplyTo, Attempts, NextAttemptAt, Status, LastError, CreatedAt, SentAt | K6. Text wird nach Versand geleert; Zeile nach 30 Tagen gelöscht. |
| `Vote` | ProductWishId, TokenHash, CreatedAt | B12. Eindeutig je (Produktwunsch, TokenHash). Gelöscht mit dem Produktwunsch. |
| `SyncRun` | Id, Kind (masterdata/stock), StartedAt, FinishedAt, Succeeded, Failed, Note | NF11, Grundlage für `/health/vendon`. 30 Tage. |

Bestände je Automat: im Arbeitsspeicher (`machineKey → {updatedAt, items[]}`), beim Neustart leer; bis zum ersten erfolgreichen Durchlauf (≈ 20 s) liefert die API „unbekannt“.

---

## 6. Schnittstellen

### 6.1 Vendon Cloud API (eingehend, lesend)

| Punkt | Festlegung |
|---|---|
| Basis-URL | `https://cloud.vendon.net/rest/v1.9.0/` (konfigurierbar) |
| Authentifizierung | Header `Authorization: Token <Schlüssel>`; Schlüssel nur serverseitig (NF5) |
| Stammdaten | `location`, `machine` – alle 15 Minuten; Zuordnung Vendon-Automat → Automatennummer über das Präfix `[NN]` im Vendon-Namen (Alpha-Erkenntnis) |
| Bestand | `machine/{id}/products` je Automat, sequenziell, alle 60 Sekunden; Zeitlimit 10 s je Aufruf |
| Gelesene Felder | `stock_id`, `type`, `name`, `amount` (Bestand), `amount_max` (Maximalfüllmenge), `selections[].selection` (Wahlnummer), `selections[].price`. Am 18.10.2026 vom Auftragnehmer an drei Automaten (170 Produktzeilen) geprüft: alle Zeilen tragen eine Maximalfüllmenge > 0 und eine numerische Wahlnummer; ein Produkt in mehreren Schächten erscheint als mehrere Zeilen gleichen Namens (Zusammenfassung siehe B1). Nicht nutzbar: Kategorie-Tags (fast alle Artikel tragen nur den Tag „Test1“), Produktbilder (nicht vorhanden; Automatenfotos als `picture_url_large` an `machine`). Alle übrigen Felder der Antwort werden ignoriert. |
| Fehlerverhalten | Nicht-2xx, Zeitüberschreitung, ungültiges JSON: Eintrag behalten, Warnung protokollieren, nächster Automat. HTTP 403/429 (Ratenlimit; in der Alpha nach ca. 150 fehlerhaften Anfragen beobachtet): Durchlauf abbrechen, Pause 5 Minuten, dann weiter |
| Abrufvolumen | ≈ 39 Aufrufe/Minute Bestand + 2 Aufrufe/15 min Stammdaten ≈ 56.000 Aufrufe/Tag. **PRÜFEN**: Abruflimit mit Vendon bestätigen; Stellschraube ist das Intervall |

### 6.2 Öffentliche API der Website (an den Browser und an Nuxt)

Alle Antworten JSON, englische Feldnamen in camelCase, `Cache-Control: no-store` für Bestand und Suche, `public, max-age=60` für Standorte.

| Endpunkt | Antwort (nur Anzeigedaten) |
|---|---|
| `GET /api/locations` | veröffentlichte Standorte: key, name, street, postalCode, city, lat, lng, note, accessHours, photoUrl, mapsUrl, machines[{key, number, label, photoUrl}] |
| `GET /api/machines/{key}/inventory` | updatedAt (ISO-Zeit, Europe/Berlin), status (current/unknown), items[{productKey, name, category, priceCents (oder null), selections[], imageUrl, availability}] – gefiltert nach B11 und L5 |
| `GET /api/search?q=` | hits[{machineKey, locationKey, products[{name, priceCents, availability}]}] |
| `GET /api/product-wishes` | veröffentlichte Vorschläge [{id, text}] ohne Stimmzahl |
| `POST /api/product-wishes` · `POST /api/product-wishes/{id}/vote` | 201 / 204; 409 bei doppelter Stimme; Spamschutz K8 |
| `POST /api/forms/{partner / wholesale / contact / application}` | 202 nach Eintrag in die Warteschlange; 400 mit Feldfehlern (deutsch) |
| `GET /health` · `GET /health/vendon` | Betriebsstatus für das Monitoring (NF10), nach außen nur `healthy`/`unhealthy` |

Seiteninhalte liest Nuxt serverseitig über Umbracos **Content Delivery API** (`/umbraco/delivery/api/v2/content`, nur im internen Netz erreichbar, mit API-Schlüssel); der Browser spricht nie direkt mit Umbraco.

### 6.3 E-Mail (ausgehend)

SMTP mit STARTTLS zum Relay, Benutzer/Passwort als Umgebungsvariable. Absender `website@smokemkk.de` (**PRÜFEN**), `Reply-To` = geprüfte Absenderadresse des Formulars. Alle Mails als Text (kein HTML), Zeichensatz UTF-8.

### 6.4 Google Analytics 4

`gtag.js` mit Mess-ID aus dem Einstellungsknoten, geladen erst nach Einwilligung; Ereignisse: `page_view` (automatisch), `form_submitted{form}`, `search{result_count}` (ohne Suchbegriff), `location_opened{location}`. Google Signals und Werbefunktionen deaktiviert.

---

## 7. Betrieb, Hosting, Wartung

### 7.1 Hosting

| Punkt | Festlegung |
|---|---|
| Anbieter / Standort | **Strato** (STRATO GmbH, Berlin), V-Server Linux, Rechenzentrum Berlin (ISO 27001), AVV mit Strato. **PRÜFEN**: Vertragspartner (OMS oder Auftragnehmer); liegt die Domain `smokemkk.de` ebenfalls bei Strato, werden die DNS-Einträge (NF8) dort gesetzt. |
| Größe | Tarif mit mind. 4 vCores, 8 GB RAM, 80 GB SSD (SQL Server benötigt mind. 2 GB; der Alpha-Server mit 0,8 GB reicht nicht). **PRÜFEN**: konkreter Strato-Tarif und Preis bei Beauftragung. |
| Betriebssystem | Ubuntu LTS, automatische Sicherheitsupdates, SSH nur mit Schlüssel, Firewall (nur 80/443/SSH). |
| Container | `caddy` (Proxy, TLS), `web` (Nuxt, Node LTS), `api` (Umbraco, .NET 10), `db` (SQL Server 2022 Express). Nur `caddy` veröffentlicht Ports. Konfiguration als Docker-Compose-Datei im Repository, Geheimnisse in einer Datei außerhalb des Repositories. |
| Testsystem | Zweite Compose-Instanz auf demselben Server unter `test.smokemkk.de` (Basic-Auth, `noindex`), eigene Datenbank, eigener Vendon-Lesezugang oder derselbe Schlüssel mit längerem Intervall. Dient der Abnahme (Lastenheft 6). |

### 7.2 Auslieferung

Git-Repository (privat) mit automatischem Build je Änderung (Backend-Build inkl. Ampel-Tests, Frontend-Build inkl. Typprüfung). Auslieferung auf Test- und Produktivsystem per Skript (Images bauen, hochladen, Container tauschen, Datenbankmigration beim Start, Gesundheitsprüfung). Rollback = vorheriges Image starten.

### 7.3 Sicherung und Wiederherstellung

Siehe NF7. Wiederherstellungstest: Sicherung auf dem Testsystem einspielen, Website prüfen, Dauer protokollieren. Umbraco-Inhalte und Medien sind in Datenbank und Medienordner vollständig enthalten; Bestände werden nicht gesichert (kommen aus Vendon).

### 7.4 Monitoring und Alarmierung

Das externe Monitoring (NF10) ruft `/`, `/health` und `/health/vendon` auf und benachrichtigt den Auftragnehmer. Die Website sendet selbst keine Alarm-E-Mails, weil ein Mailausfall sonst seinen eigenen Alarm unterdrücken würde. OMS erhält einen monatlichen Verfügbarkeitsbericht.

### 7.5 Wartung

Nach Wartungsvertrag (NF13): monatliches Wartungsfenster nachts mit 48 h Ankündigung; Umbraco-, .NET-, Node- und Betriebssystem-Updates; jährlicher Restore-Test; jährliche Prüfung des Diensteverzeichnisses.

---

## 8. Abnahme und Testkonzept

1. Testsystem mit Testdaten: ein Test-Standort mit zwei Test-Automaten in Vendon (von OMS anzulegen, **PRÜFEN**), damit Planogramm-Änderungen und Abverkäufe gefahrlos ausgelöst werden können; Testkonten bei Gmail, Outlook, GMX (NF8).
2. Testprotokoll je Anforderungsnummer: Tabelle mit Nr., Testschritt, Erwartung (= Akzeptanzkriterium des Lastenhefts + Ergänzungen aus Kapitel 3/4), Ergebnis, Tester, Datum. Vorlage liefert der Auftragnehmer vor Umsetzungsbeginn.
3. Automatisierte Prüfungen bei jedem Build: Ampelregel mit den Fällen aus B2; Ausblendlogik B11 (global, je Automat, Vorrang); Header-Injection K5; Spamschutz K8; Formularvalidierung.
4. Netzwerkprüfung (B2, L3, L6, NF6, ST3, ST4): vollständiger Mitschnitt eines Besuchs ohne und mit Einwilligung, ausgewertet und dem Protokoll beigelegt.
5. Geräteprüfung (NF1): alle Funktionen auf iPhone, Android, Desktop.
6. Redaktionsprüfung (A1, A2, NF12): OMS-Mitarbeitende führen die Pflegeaufgaben anhand der Kurzanleitung selbst durch.
7. Go-Live-Voraussetzung (Lastenheft 6): alle Muss-Anforderungen ohne offenen Fehler; Rechtstexte (L1, L2), Inhaltsmatrix (L5), Diensteverzeichnis (L7), AVV (NF3), Restore-Test (NF7), DNS/Mail-Test (NF8) liegen vor.

---

## 9. Aufwandsschätzung und Umsetzungsreihenfolge

Richtwerte in Personentagen (PT) auf Basis dieses Lösungskonzepts; Genauigkeit ±30 %. Grundlage für ein Festpreisangebot nach Freigabe des Pflichtenhefts und Klärung der Punkte in Kapitel 10. Nicht enthalten: Rechtstexte, Fotos und Texte (Abgrenzung), Hosting- und Dienstkosten, Wartung.

| Block | Inhalt | Prio | PT |
|---|---|---|---|
| 1 | Projekt- und Betriebsgrundlage: Repository, Build, Compose, Caddy/TLS, Test- und Produktivsystem, Domain/Mail-DNS, Backup-Skript, Monitoring | Muss | 5–7 |
| 2 | Umbraco: Installation, Dokumenttypen (Kap. 5.2), Benutzergruppen, 2FA, Sperre, deutsche Oberfläche, Medien | Muss | 5–8 |
| 3 | Vendon-Sync: Stammdaten → Umbraco-Inhalte, Bestand im Minutentakt, Produktschlüssel, Kategorieregel, Ampel inkl. Tests, Health-Endpunkte | Muss | 7–10 |
| 4 | Öffentliche API: Standorte, Sortiment (B11, L5-Filter), Suche, Produktwunsch/Abstimmung, Formulare, Spamschutz | Muss | 6–8 |
| 5 | Design: Moodboard, Klick-Dummy, Freigabe (NF2) | Muss | 4–6 |
| 6 | Frontend Nuxt: Layout nach CI, Startseite, Standortfinder (Karte, Liste, Suche), Standortdetail mit Sortiment, Filter, Ampel, Produktsuche, Produktwunsch, Inhaltsseiten, 18+-Dialog, Consent-Banner, GA4, SEO-Metadaten | Muss | 14–20 |
| 7 | Formulare K1–K3 + Mail-Warteschlange, Vorlagen, Header-Schutz, Relay-Anbindung | Muss | 4–6 |
| 8 | Recht und Betrieb: Diensteverzeichnis, Security-Header, Logs, Restore-Test, Kurzanleitung, Einweisung | Muss | 3–5 |
| 9 | Test und Abnahme: Testprotokoll, Geräteprüfung, Netzwerkprüfung, Fehlerbehebung, Go-Live | Muss | 6–9 |
| **Summe Muss** | | | **54–79 PT** |
| 10 | ST3 „in meiner Nähe“ | Soll | 1 |
| 11 | K4 Karriereseite und Bewerbungsformular | Soll | 2–3 |
| 12 | K7 Eingangsbestätigung | Soll | 1 |
| 13 | A5 Änderungsprotokoll (Umbraco-Bordmittel, Konfiguration und Test) | Soll | 0,5 |
| 14 | NF9–NF11 Performance-Optimierung, Monitoring-Berichte, Log-Auswertung über den Grundumfang hinaus | Soll | 2–3 |
| **Summe Soll** | | | **6,5–8,5 PT** |
| 15 | A3 Aktionsbanner (Vorschlag: in Grundumfang) | Kann | 1 |
| 16 | K11 Formulareingänge im Backoffice mit Löschlauf | Kann | 3–4 |
| **Summe Kann** | | | **4–5 PT** |

**Reihenfolge (Lastenheft 2.1: Muss vor Soll vor Kann):** Block 1–3 (Grundlage, CMS, Sync) → Block 5 (Design, parallel) → Block 4 + 6 (API und Frontend) → Block 7 → Block 8 → Soll-Blöcke, sobald die Muss-Blöcke auf dem Testsystem stehen → Block 9. Meilensteine: M1 Design freigegeben · M2 Standortfinder mit Live-Ampel auf dem Testsystem · M3 Formulare und Admin vollständig · M4 Abnahme · M5 Go-Live.

**Kritischer Pfad:** Die Inhaltsmatrix (L5) entscheidet, was im Sortimentsbereich gebaut werden darf. Liegt sie bei M2 nicht vor, wird der Sortimentsbereich zunächst nur für Drinks und Snacks abgenommen.

---

## 10. Annahmen und offene Punkte (PRÜFEN)

| # | Punkt | Wer | Bis |
|---|---|---|---|
| 1 | **Inhaltsmatrix (L5)** je Produktgruppe und Darstellungsart, schriftlich mit Prüfer und Datum; entscheidet über Vapes/Tabak/Rauchzubehör im Sortiment, in der Suche und in den Metadaten. | OMS / Rechtsberatung | vor M2 |
| 2 | **Vendon-Voraussetzungen:** Wahlnummer und Maximalfüllmenge je Schacht sind in der API vorhanden (am 18.10.2026 geprüft, Kapitel 6.1). Offen: schriftliche Bestätigung des Abruflimits für ≈ 56.000 Aufrufe/Tag (die Alpha läuft seit 08.10.2026 mit diesem Volumen ohne Sperre), ein eigener API-Schlüssel mit reinen Leserechten, Stabilität der Artikel-IDs. | OMS, Vendon | vor Angebot |
| 3 | **Verfahren „eine Stimme je Gerät“** (B12, Kapitel 3.3): Cookie-Token ohne Einwilligung (§ 25 Abs. 2 Nr. 2 TDDDG) oder mit Hinweis/Einwilligung am Button. | Rechtsberatung | vor M2 |
| 4 | **Löschfristen** (K10). Vorschlag des Auftragnehmers: Bewerbungen 6 Monate nach Absage (AGG-Frist, inkl. nachgereichter Unterlagen im Postfach); Standortpartner- und Mengenanfragen 12 Monate nach letztem Kontakt; Störungsmeldungen 12 Monate; Produktwünsche bis zur Löschung durch OMS; Stimmen mit dem Vorschlag; Mail-Metadaten 30 Tage; Server-Logs mit IP 7 Tage. Die Fristen im Postfach `info@` setzt OMS um. | Rechtsberatung, OMS | vor M3 |
| 5 | **OpenStreetMap-Kacheln** (L6): berechtigtes Interesse oder Zwei-Klick-Karte. | Rechtsberatung | vor M2 |
| 6 | Texte **Impressum** und **Datenschutzerklärung** (L1, L2); der Auftragnehmer liefert Anhang B als Zuarbeit. | OMS / Rechtsberatung | vor M4 |
| 7 | **CI-Unterlagen** (Logo in Vektorform, Farben, Schriften mit Lizenz für Web-Einbettung). | OMS | vor Block 5 |
| 8 | **Anbieter und Vertragspartner:** Hosting = Strato (gesetzt). Offen: Strato-Tarif, Backup-Speicher (HiDrive oder Backup-Add-on), SMTP-Relay und externes Monitoring (jeweils EU, AVV). Vorschlag: Verträge laufen auf OMS, der Auftragnehmer verwaltet. | OMS, Auftragnehmer | vor Block 1 |
| 9 | **DNS-Zugang** für `smokemkk.de` (SPF, DKIM, DMARC, A/AAAA, `test.`-Subdomain) und Absenderadresse `website@smokemkk.de`. | OMS | vor Block 1 |
| 10 | **Test-Standort in Vendon** mit zwei Test-Automaten für die Abnahme. | OMS | vor M2 |
| 11 | **Alpha-Server** (31.70.83.196): Abschaltung nach Go-Live. | OMS, Auftragnehmer | M5 |
| 12 | **BFSG**: Nicht Teil dieses Projekts. Die Website wird nach den Grundregeln der Barrierefreiheit gebaut (Tastaturbedienung, Kontraste, Alt-Texte, Textalternative zur Karte); eine formale Prüfung erfolgt spätestens mit dem Shop. | — | — |
| 13 | **Annahme:** Vendon bleibt alleinige Quelle für Preise; es gibt keine standortabhängigen Preise außerhalb Vendons. | OMS | — |
| 14 | **Annahme:** Alle E-Mails sind Textmails; es gibt kein HTML-Mail-Design. | OMS | — |

---

## 11. Genehmigung

Mit Unterschrift geben Auftraggeber und Auftragnehmer dieses Pflichtenheft als Grundlage für Angebot, Umsetzung und Abnahme frei. Änderungen nach Freigabe werden als nummerierte Änderungsanträge mit Auswirkung auf Aufwand und Termin dokumentiert.

| | Datum | Name | Unterschrift |
|---|---|---|---|
| Auftraggeber (OMS GmbH) | | | |
| Auftragnehmer (Gabriel Dickert) | | | |

---

## Anhang A: Begriffe

- **Ampel / Ampelstufe:** Verfügbarkeitsanzeige je Produkt in vier Zuständen: verfügbar, nur noch wenige, ausverkauft, unbekannt.
- **Backoffice:** die Umbraco-Administrationsoberfläche unter `/umbraco`.
- **Content Delivery API:** Umbracos Lesezugriff auf Inhalte als JSON, von Nuxt serverseitig genutzt.
- **Dokumenttyp:** Vorlage für einen Inhaltstyp in Umbraco (Felder, Regeln).
- **Planogramm:** Belegung eines Automaten: welcher Schacht welches Produkt mit welcher Wahlnummer, Menge und Maximalfüllmenge enthält.
- **Produktschlüssel:** eigener, stabiler Schlüssel der Website je Produkt (Kapitel 5.2).
- **Sync:** Hintergrunddienst, der Vendon-Daten in die Website überträgt.
- **SSR:** Server-Side-Rendering; die Seite wird fertig als HTML ausgeliefert, nicht erst im Browser zusammengebaut.
- **2FA / TOTP:** Zwei-Faktor-Anmeldung mit zeitbasiertem Einmalcode aus einer Authenticator-App.

## Anhang B: Diensteverzeichnis (Entwurf, L7)

| Dienst | Zweck | Datenarten | Empfänger / Standort | Rechtsgrundlage (Vorschlag, **PRÜFEN**) | AVV |
|---|---|---|---|---|---|
| Hosting (V-Server) | Betrieb der Website | alle Daten der Website, Server-Logs mit IP (7 Tage) | STRATO GmbH, Berlin | Art. 6 Abs. 1 lit. f DSGVO | ja |
| Vendon Cloud | Bestandsdaten (nur lesend) | keine personenbezogenen Daten | Vendon, EU | — | nein (keine personenbezogenen Daten) |
| OpenStreetMap-Kacheln | Kartendarstellung | IP-Adresse, Kachelanfragen | OpenStreetMap Foundation, Vereinigtes Königreich (Angemessenheitsbeschluss) | Art. 6 Abs. 1 lit. f oder Einwilligung (Kap. 10 #5) | — |
| Google Maps (Link) | Routenplanung auf Wunsch | Zieladresse; nach Klick gelten Googles Bedingungen | Google Ireland | Nutzerhandlung | — |
| SMTP-Relay | Formular-Mails | Formularinhalte, E-Mail-Adressen | Anbieter lt. Kap. 10 #8, EU | Art. 6 Abs. 1 lit. b/f | ja |
| Google Analytics 4 | Reichweitenmessung | pseudonyme Nutzungsdaten, Ereignisse ohne Inhalte | Google Ireland / Google LLC (EU-US Data Privacy Framework) | Einwilligung Art. 6 Abs. 1 lit. a, § 25 Abs. 1 TDDDG | ja (Google-Standardvertrag) |
| Externes Monitoring | Verfügbarkeitsprüfung | keine Besucherdaten | Anbieter lt. Kap. 10 #8, EU | — | ja |
| Backup-Speicher | Sicherung | verschlüsselte Sicherungen aller Daten | STRATO GmbH (HiDrive / Backup-Speicher, Kap. 10 #8), Deutschland | Art. 6 Abs. 1 lit. f | ja |
| Cookie `smk_consent` | Einwilligungsstatus | Entscheidung, 12 Monate | nur Browser | § 25 Abs. 2 Nr. 2 TDDDG | — |
| Cookie `smk_vote` | eine Stimme je Gerät | Zufallstoken, 24 Monate | nur Browser, Hash auf dem Server | § 25 Abs. 2 Nr. 2 TDDDG (Kap. 10 #3) | — |
| Speicher 18+-Bestätigung | Jugendschutz-Dialog nicht wiederholen | Ja/Nein | nur Browser (localStorage) | § 25 Abs. 2 Nr. 2 TDDDG | — |
