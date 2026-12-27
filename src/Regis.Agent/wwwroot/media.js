"use strict";

const panneau = document.getElementById("media");
const pochette = document.getElementById("pochette");

// "null" (texte) : Spotify fermé ; null : état inconnu (PC injoignable).
function afficherMedia(donnees) {
  const morceau = donnees && JSON.parse(donnees);
  panneau.hidden = false;
  document.getElementById("titre").textContent =
    morceau ? morceau.titre : donnees ? "Spotify fermé ou sans lecture" : "État inconnu";
  document.getElementById("artiste").textContent = morceau?.artiste ?? "";

  const image = morceau?.pochette ? "/api/media/pochette?v=" + morceau.pochette : null;
  if (!image) {
    pochette.hidden = true;
    pochette.removeAttribute("src");
  } else if (pochette.getAttribute("src") !== image) {
    pochette.hidden = false;
    pochette.src = image;
  }

  for (const bouton of panneau.querySelectorAll("button")) bouton.disabled = !morceau;
  const lecture = panneau.querySelector("[data-media=lecture]");
  lecture.textContent = morceau?.lecture ? "⏸" : "▶";
  lecture.setAttribute("aria-label", morceau?.lecture ? "Pause" : "Lecture");
}

pochette.addEventListener("error", () => (pochette.hidden = true));

panneau.addEventListener("click", async ({ target }) => {
  const commande = target.dataset.media;
  if (!commande) return;
  let statut = 0;
  try {
    statut = (await fetch("/api/media/" + commande, { method: "POST" })).status;
  } catch {
    // PC injoignable : traité comme un échec.
  }
  if (statut === 401) return demanderAppairage();
  navigator.vibrate?.(statut === 204 ? 40 : [80, 60, 80]);
  if (statut !== 204) etat.textContent = "Spotify : échec";
});
