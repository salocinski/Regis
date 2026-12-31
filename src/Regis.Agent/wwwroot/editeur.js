"use strict";

// Éditeur de regis.json, utilisable seulement depuis le PC avec l'adresse affichée dans la console.
(() => {
  const jeton = location.hash.slice(1);
  // Le jeton ne reste ni dans la barre d'adresse ni dans l'historique ; une nouvelle adresse collée recharge la page.
  history.replaceState(null, "", location.pathname);
  addEventListener("hashchange", () => location.reload());
  const message = document.getElementById("message");
  const boutons = document.getElementById("boutons");
  const pages = document.getElementById("pages");
  const applications = document.getElementById("applications");
  const enregistrer = document.getElementById("enregistrer");

  function champ(classe, nom, valeur) {
    const entree = document.createElement("input");
    entree.className = classe;
    entree.placeholder = nom;
    entree.setAttribute("aria-label", nom);
    entree.value = valeur ?? "";
    return entree;
  }

  function choix(classe, nom, options, valeur) {
    const liste = document.createElement("select");
    liste.className = classe;
    liste.setAttribute("aria-label", nom);
    for (const [v, texte] of options) liste.add(new Option(texte, v));
    liste.value = valeur;
    return liste;
  }

  function action(texte, nom, faire) {
    const bouton = document.createElement("button");
    bouton.type = "button";
    bouton.textContent = texte;
    bouton.setAttribute("aria-label", nom);
    bouton.addEventListener("click", faire);
    return bouton;
  }

  function ligneBouton(b = {}) {
    const ligne = document.createElement("li");
    ligne.dataset.id = b.id ?? "b" + Date.now().toString(36) + Math.floor(Math.random() * 1000);
    const type = b.touches != null ? "touches" : b.action != null ? "action" : "cible";
    ligne.append(
      champ("icone", "Icône", b.icone),
      champ("libelle", "Libellé", b.libelle),
      choix("type", "Type", [["cible", "Ouvrir"], ["touches", "Raccourci clavier"], ["action", "Action intégrée"]], type),
      champ("valeur", "Fichier, site, touches ou micro", b[type]),
      champ("arguments", "Arguments (facultatif)", b.arguments),
      action("↑", "Monter", () => ligne.previousElementSibling?.before(ligne)),
      action("↓", "Descendre", () => ligne.nextElementSibling?.after(ligne)),
      action("✕", "Supprimer", () => ligne.remove()),
    );
    boutons.append(ligne);
  }

  function lignePage(application = "", page = "actions") {
    const ligne = document.createElement("li");
    ligne.append(
      champ("application", "Processus", application),
      choix("page", "Page", [["accueil", "Accueil"], ["audio", "Mixeur"], ["actions", "Actions"]], page),
      action("✕", "Supprimer", () => ligne.remove()),
    );
    pages.append(ligne);
  }

  function lire() {
    const valeur = (ligne, classe) => ligne.querySelector("." + classe).value.trim();
    return {
      boutons: [...boutons.children].map((ligne) => ({
        id: ligne.dataset.id,
        libelle: valeur(ligne, "libelle"),
        icone: valeur(ligne, "icone") || null,
        arguments: valeur(ligne, "arguments") || null,
        [valeur(ligne, "type")]: valeur(ligne, "valeur"),
      })),
      pagesParApplication: Object.fromEntries(
        [...pages.children].map((ligne) => [valeur(ligne, "application"), valeur(ligne, "page")]),
      ),
    };
  }

  async function appeler(options = {}) {
    return fetch("/editeur-api/config", {
      ...options,
      headers: { "X-Regis-Editeur": jeton, "Content-Type": "application/json" },
    });
  }

  async function charger() {
    const reponse = await appeler();
    if (!reponse.ok) {
      message.textContent = reponse.status === 403
        ? "Accès refusé : ouvrez sur le PC l'adresse « Éditeur » affichée par la console."
        : (await reponse.json()).detail;
      return;
    }
    const donnees = await reponse.json();
    donnees.boutons.forEach(ligneBouton);
    Object.entries(donnees.pagesParApplication).forEach(([a, p]) => lignePage(a, p));
    for (const { nom, chemin } of donnees.applications) applications.add(new Option(nom, chemin));
    enregistrer.disabled = false;
    message.textContent = "";
  }

  document.getElementById("ajouter").addEventListener("click", () => ligneBouton());
  document.getElementById("ajouter-page").addEventListener("click", () => lignePage());
  applications.addEventListener("change", () => {
    if (!applications.value) return;
    ligneBouton({ libelle: applications.selectedOptions[0].text, icone: "▶", cible: applications.value });
    applications.value = "";
  });
  enregistrer.addEventListener("click", async () => {
    const noms = [...pages.querySelectorAll(".application")].map((c) => c.value.trim().toLowerCase());
    if (new Set(noms).size !== noms.length) {
      message.textContent = "Refusé : deux règles de page pour la même application.";
      scrollTo(0, 0);
      return;
    }
    const reponse = await appeler({ method: "POST", body: JSON.stringify(lire()) }).catch(() => null);
    message.textContent = reponse?.ok
      ? "Enregistré : le téléphone se met à jour."
      : "Refusé : " + ((await reponse?.json().catch(() => null))?.detail ?? "PC injoignable ou accès refusé.");
    scrollTo(0, 0);
  });

  charger().catch(() => (message.textContent = "PC injoignable."));
})();
