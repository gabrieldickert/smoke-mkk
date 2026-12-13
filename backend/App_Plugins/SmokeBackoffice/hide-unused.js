// appEntryPoint (docs/PLAN.md §5.16, ticket R-B25): hides Umbraco items this site does not use, for every user, admins
// included. Aliases from the installed 17.8.2 manifests (umbraco/backoffice/packages/*/umbraco-package*.js):
//   Umb.Section.Members (Mitglieder), Umb.Section.Translation (Übersetzung), Umb.Section.Packages (Pakete),
//   Umb.Dashboard.UmbracoNews (Content dashboard "Lassen Sie uns beginnen"),
//   Umb.Dashboard.RedirectManagement ("URL-Weiterleitungen verwalten"; Nuxt does the routing, Umbraco's redirects never
//   reach the site). Reversible: remove an alias here.
// ponytail: the aliases follow Umbraco's version; check them after every upgrade (a renamed alias silently shows again).
export const HIDDEN = [
  'Umb.Section.Members',
  'Umb.Section.Translation',
  'Umb.Section.Packages',
  'Umb.Dashboard.UmbracoNews',
  'Umb.Dashboard.RedirectManagement',
];

// 17.8.2's exclude() takes one alias per call (libs/extension-api), so one call each.
export const onInit = (host, extensionRegistry) => {
  for (const alias of HIDDEN) extensionRegistry.exclude(alias);
};
