"use strict";

const etat = document.getElementById("etat");
const formulaire = document.getElementById("appairage");
const grille = document.getElementById("grille");
let canal = null;
// "coupe", "actif", "absent" ou null (inconnu).
let micro = null;

function demanderAppairage() {
  canal?.close();
  canal = null;
  grille.replaceChildren();
  document.getElementById("media").hidden = true;
  formulaire.hidden = false;
  etat.textContent = "Téléphone non appairé.";
}

async function charger() {
  const reponse = await fetch("/api/boutons");
  if (reponse.status === 401) return demanderAppairage();
  if (!reponse.ok) {
    grille.replaceChildren();
    etat.textContent = "Configuration invalide : voir le PC.";
    return;
  }
  const boutons = await reponse.json();
  formulaire.hidden = true;
  grille.replaceChildren(...boutons.map(creerBouton));
  afficherMicro();
  etat.textContent = "Connecté";
}

function afficherMicro() {
  const texte = { coupe: "Coupé", actif: "Ouvert", absent: "Aucun micro" }[micro] ?? "État inconnu";
  for (const bouton of grille.querySelectorAll("[data-action=micro]")) {
    bouton.classList.toggle("coupe", micro === "coupe");
    bouton.querySelector("small").textContent = texte;
  }
}

function creerBouton({ id, libelle, icone, action }) {
  const bouton = document.createElement("button");
  const image = document.createElement("span");
  image.setAttribute("aria-hidden", "true");
  image.textContent = icone ?? "▶";
  bouton.append(image, libelle);
  if (action) {
    bouton.dataset.action = action;
    bouton.append(document.createElement("small"));
  }
  bouton.addEventListener("click", () => agir(bouton, id, libelle, action));
  return bouton;
}

async function agir(bouton, id, libelle, action) {
  let statut = 0;
  try {
    statut = (await fetch("/api/actions/" + encodeURIComponent(id), { method: "POST" })).status;
  } catch {
    // PC injoignable : traité comme un échec.
  }
  if (statut === 401) return demanderAppairage();
  const reussi = statut === 204;
  navigator.vibrate?.(reussi ? 40 : [80, 60, 80]);
  etat.textContent = libelle + (reussi ? (action ? " : fait" : " : lancé") : " : échec");
  bouton.classList.add(reussi ? "ok" : "echec");
  setTimeout(() => bouton.classList.remove("ok", "echec"), 600);
}

function ecouter() {
  canal?.close();
  canal = new EventSource("/api/evenements");
  canal.addEventListener("boutons", () => charger().catch(() => {}));
  canal.addEventListener("micro", ({ data }) => {
    micro = data;
    afficherMicro();
  });
  canal.addEventListener("media", ({ data }) => afficherMedia(data));
  canal.onerror = () => {
    // Ne pas laisser croire que le micro est toujours dans le dernier état reçu.
    micro = null;
    afficherMicro();
    afficherMedia(null);
    etat.textContent = "PC injoignable, reconnexion…";
    // Fermé par le navigateur (refus HTTP) : vérifier l'appairage puis réessayer.
    if (canal.readyState === EventSource.CLOSED) setTimeout(demarrer, 3000);
  };
  canal.onopen = () => (etat.textContent = "Connecté");
}

async function demarrer() {
  try {
    await charger();
    if (formulaire.hidden) ecouter();
  } catch {
    etat.textContent = "PC injoignable, reconnexion…";
    setTimeout(demarrer, 3000);
  }
}

formulaire.addEventListener("submit", async (evenement) => {
  evenement.preventDefault();
  const champ = document.getElementById("code");
  const reponse = await fetch("/api/appairage", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ code: champ.value }),
  }).catch(() => null);
  champ.value = "";
  if (reponse?.ok) return demarrer();
  etat.textContent = "Code refusé ou expiré. Relancer Regis sur le PC avec --appairer.";
});

demarrer();
