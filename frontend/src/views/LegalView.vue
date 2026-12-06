<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { GA_ID } from '../analytics'

const route = useRoute()
const isImprint = computed(() => route.name === 'impressum')

// Datenschutzerklärung: docs/PLAN.md §6.1 (F43), verbatim — edit it there first. F44: section 2
// has a variant and "Statistik mit Google Analytics" exists only when GA is configured; the
// numbers come from the rendered order (template), not from here.
const REST =
  'Daten, die beim Aufruf der Seite technisch anfallen, werden nur genutzt, um dir die Seite auszuliefern und sie sicher zu betreiben.'
const PRIVACY: { title: string; body: string }[] = [
  {
    title: 'Wer ist verantwortlich?',
    body: 'OMS GmbH, Füllweinstraße 4, 63619 Bad Orb. E-Mail: info@smokemkk.de. Smoke MKK ist eine Marke der OMS GmbH.',
  },
  {
    title: 'Das Wichtigste in Kürze',
    body: GA_ID
      ? `Ohne deine Zustimmung setzen wir keine Cookies und kein Tracking ein; Google Analytics läuft nur, wenn du es erlaubst (Abschnitt „Statistik mit Google Analytics“). Du brauchst kein Konto. ${REST}`
      : `Wir setzen keine Cookies, kein Tracking und keine Analyse-Tools ein, und du brauchst kein Konto. ${REST}`,
  },
  {
    title: 'Hosting und Server-Logdateien',
    body: 'Diese Website liegt bei GitHub Pages, einem Dienst der GitHub Inc., 88 Colin P. Kelly Jr. Street, San Francisco, CA 94107, USA. Beim Aufruf verarbeitet GitHub deine IP-Adresse, Datum und Uhrzeit, die aufgerufene Seite, die zuvor besuchte Seite und Angaben zu Browser und Betriebssystem, um die Seite auszuliefern und Angriffe abzuwehren. Dabei können Daten in die USA übermittelt werden; GitHub stützt solche Übermittlungen nach eigenen Angaben auf das EU-US Data Privacy Framework und Standardvertragsklauseln. Rechtsgrundlage ist unser berechtigtes Interesse an einer sicheren, funktionierenden Website (Art. 6 Abs. 1 lit. f DSGVO). Mehr dazu: https://docs.github.com/de/site-policy/privacy-policies/github-general-privacy-statement',
  },
  {
    title: 'Karte (OpenStreetMap)',
    body: 'Die Karte im Bereich „Find your spot“ lädt Kartenkacheln von Servern der OpenStreetMap Foundation, St John’s Innovation Centre, Cowley Road, Cambridge, CB4 0WS, Vereinigtes Königreich. Dabei erhält die OpenStreetMap Foundation deine IP-Adresse und Angaben zu deinem Browser. Für das Vereinigte Königreich gilt ein Angemessenheitsbeschluss der EU-Kommission. Rechtsgrundlage ist unser berechtigtes Interesse, dir die Standorte auf einer Karte zu zeigen (Art. 6 Abs. 1 lit. f DSGVO). Die Liste der Standorte neben der Karte funktioniert auch ohne sie. Mehr dazu: https://osmfoundation.org/wiki/Privacy_Policy',
  },
  {
    title: 'Dein Standort',
    body: 'Wenn du den nächsten Automaten suchen lässt (zum Beispiel über „Automat finden“), fragt dein Browser, ob die Website deinen Standort verwenden darf. Nur wenn du zustimmst, wird er genutzt – ausschließlich in deinem Browser, um die nächstgelegenen Automaten zu markieren und zu sortieren. Dein Standort wird weder gespeichert noch an uns oder Dritte übertragen. Rechtsgrundlage ist deine Einwilligung (Art. 6 Abs. 1 lit. a DSGVO); du kannst sie jederzeit in den Einstellungen deines Browsers widerrufen.',
  },
  {
    title: 'Altersabfrage',
    body: 'Beim ersten Besuch fragen wir, ob du mindestens 18 Jahre alt bist. Bestätigst du das, speichern wir einen Eintrag („ageConfirmed“) im lokalen Speicher deines Browsers, damit die Frage nicht bei jedem Besuch wieder erscheint. Der Eintrag verlässt deinen Browser nicht; du kannst ihn jederzeit löschen, indem du die Websitedaten in deinem Browser löschst. Rechtsgrundlage ist § 25 Abs. 2 Nr. 2 TDDDG, weil der Eintrag für die von dir gewünschte Nutzung unbedingt erforderlich ist.',
  },
  ...(GA_ID
    ? [
        {
          title: 'Statistik mit Google Analytics',
          body: 'Wenn du im Hinweis „Statistik erlauben?“ auf „Alle akzeptieren“ klickst, nutzen wir Google Analytics 4, einen Dienst der Google Ireland Limited, Gordon House, Barrow Street, Dublin 4, Irland. Google Analytics zählt Seitenaufrufe, Suchen auf unserer Seite (nur die Zahl der Treffer, nie den Suchbegriff) und welche Standorte geöffnet werden. Dafür speichert es Cookies (_ga) für bis zu 12 Monate und verarbeitet deine IP-Adresse sowie Angaben zu Gerät und Browser. Google Signals und Werbefunktionen sind ausgeschaltet; die Daten werden bei Google nach 2 Monaten gelöscht. Dabei können Daten an Google LLC in den USA übermittelt werden; Google stützt solche Übermittlungen nach eigenen Angaben auf das EU-US Data Privacy Framework. Rechtsgrundlage ist deine Einwilligung (Art. 6 Abs. 1 lit. a DSGVO, § 25 Abs. 1 TDDDG). Du kannst sie jederzeit über „Cookie-Einstellungen“ unten auf jeder Seite widerrufen; dann wird nichts mehr gemessen und die Cookies werden gelöscht. Deine Entscheidung speichern wir im lokalen Speicher deines Browsers („consent“), damit wir nicht bei jedem Besuch fragen. Mehr dazu: https://policies.google.com/privacy',
        },
      ]
    : []),
  {
    title: 'Schriften',
    body: 'Alle Schriften werden mit der Website selbst ausgeliefert. Es werden keine Schriften von Drittanbietern wie Google Fonts geladen.',
  },
  {
    title: 'Links zu Instagram und Google Maps',
    body: 'Die Seite enthält Links zu unserem Instagram-Profil und zur Routenplanung in Google Maps. Das sind einfache Links: Erst wenn du darauf klickst, wirst du zum jeweiligen Anbieter weitergeleitet, und erst dann erhält er Daten von dir. Für die Verarbeitung dort ist der Anbieter verantwortlich – für Instagram die Meta Platforms Ireland Ltd., für Google Maps die Google Ireland Ltd.',
  },
  {
    title: 'Kontakt per E-Mail',
    body: 'Wenn du uns eine E-Mail schreibst, verarbeiten wir deine E-Mail-Adresse und den Inhalt deiner Nachricht, um dein Anliegen zu bearbeiten. Rechtsgrundlage ist Art. 6 Abs. 1 lit. b DSGVO, wenn es um einen Vertrag oder eine Anfrage dazu geht, sonst unser berechtigtes Interesse an der Beantwortung (Art. 6 Abs. 1 lit. f DSGVO). Wir löschen die Daten, sobald sie nicht mehr nötig sind und keine gesetzlichen Aufbewahrungspflichten entgegenstehen.',
  },
  {
    title: 'Deine Rechte',
    body: 'Du hast das Recht auf Auskunft (Art. 15 DSGVO), Berichtigung (Art. 16), Löschung (Art. 17), Einschränkung der Verarbeitung (Art. 18) und Datenübertragbarkeit (Art. 20). Verarbeitungen auf Grundlage unseres berechtigten Interesses kannst du widersprechen (Art. 21). Eine Einwilligung kannst du jederzeit mit Wirkung für die Zukunft widerrufen. Schreib uns dazu an info@smokemkk.de. Außerdem kannst du dich bei einer Datenschutz-Aufsichtsbehörde beschweren, zum Beispiel beim Hessischen Beauftragten für Datenschutz und Informationsfreiheit: https://datenschutz.hessen.de',
  },
  {
    title: 'Stand',
    body: 'Stand: Dezember 2026. Ändert sich die Website, zum Beispiel durch neue Dienste, passen wir diese Erklärung an.',
  },
]

// Splits a paragraph into text and link parts: external URLs and the mail address (§6.1 "Rendering").
const parts = (body: string) =>
  body.split(/(https:\/\/\S+|info@smokemkk\.de)/).map((text) => ({
    text,
    href: text.startsWith('https://') ? text : text.includes('@') ? `mailto:${text}` : null,
  }))

// The Impressum's mail-link look (F40), for the links below.
const link =
  'rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary'
</script>

<template>
  <article class="mx-auto max-w-3xl px-4 py-16">
    <!-- F24: "Datenschutzerklärung" is one long word; hyphenation (lang="de") and break-words keep it
         inside a 320 px column (F34: Anton is condensed, so text-3xl fits there). -->
    <h1 class="heading text-3xl hyphens-auto break-words sm:text-5xl">
      {{ isImprint ? 'Impressum' : 'Datenschutzerklärung' }}
    </h1>
    <!-- §6 legal.imprint.* (F40), exactly this text in this order; body 18 px, leading-relaxed
         (ui-ux-pro-max "Line Height"), the mail link underlined like the footer's. -->
    <!--
      TODO (operator): still missing before launch, per docs/PLAN.md §6 legal.imprint.* (the owner
      supplies them, the PM adds the §6 rows; nothing here is invented):
      - Vertreten durch (Geschäftsführer)
      - Registereintrag (Amtsgericht + HRB)
      - Umsatzsteuer-ID (if any)
      - optional second fast contact channel (phone), if the owner wants one
      - consumer-dispute line (§ 36 VSBG), if OMS has more than 10 employees
    -->
    <div v-if="isImprint" class="mt-6 text-lg leading-relaxed">
      <p>Angaben gemäß § 5 DDG</p>
      <address class="mt-4 not-italic">
        OMS GmbH<br />
        Füllweinstraße 4<br />
        63619 Bad Orb
      </address>
      <h2 class="heading mt-10 text-2xl sm:text-3xl">Kontakt</h2>
      <p class="mt-3">
        E-Mail:
        <a
          href="mailto:info@smokemkk.de"
          class="rounded-md underline decoration-foreground/40 decoration-1 underline-offset-4 transition-colors duration-200 hover:decoration-primary"
          >info@smokemkk.de</a
        >
      </p>
      <p class="mt-6">Smoke MKK ist eine Marke der OMS GmbH.</p>
    </div>
    <!-- §6.1 (F43): the Datenschutzerklärung, verbatim; same type as the Impressum. URLs break
         anywhere (wrap-anywhere), so the long GitHub link stays inside a 320 px column. -->
    <div v-else class="mt-6 text-lg leading-relaxed">
      <section v-for="(s, i) in PRIVACY" :key="s.title">
        <h2 :class="['heading text-2xl sm:text-3xl', i && 'mt-10']">{{ i + 1 }}. {{ s.title }}</h2>
        <p class="mt-3">
          <template v-for="(p, j) in parts(s.body)" :key="j"
            ><a
              v-if="p.href"
              :href="p.href"
              :class="[link, p.href.startsWith('https:') && 'wrap-anywhere']"
              v-bind="p.href.startsWith('https:') ? { target: '_blank', rel: 'noopener' } : {}"
              >{{ p.text }}</a
            ><template v-else>{{ p.text }}</template></template
          >
        </p>
      </section>
    </div>
  </article>
</template>
