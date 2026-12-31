"use strict";

// Pages côte à côte (balayage natif), onglets et mesures. Réutilise formulaire, pages et onglets de app.js.
(() => {
  onglets.addEventListener("click", ({ target }) => {
    const page = target.dataset.page;
    if (page) document.getElementById(page).scrollIntoView({ behavior: "smooth", inline: "start", block: "nearest" });
  });

  // L'onglet courant suit aussi le balayage au doigt.
  pages.addEventListener("scroll", () => {
    const courant = Math.round(pages.scrollLeft / pages.clientWidth);
    onglets.querySelectorAll("[data-page]").forEach((onglet, i) => {
      if (i === courant) onglet.setAttribute("aria-current", "page");
      else onglet.removeAttribute("aria-current");
    });
  });

  document.getElementById("actualiser").addEventListener("click", () => location.reload());

  // Android n'autorise le verrouillage en paysage qu'en plein écran.
  document.getElementById("plein").addEventListener("click", async () => {
    if (document.fullscreenElement) return document.exitFullscreen();
    await document.documentElement.requestFullscreen?.().catch(() => {});
    await screen.orientation?.lock?.("landscape").catch(() => {});
  });

  // Écran toujours allumé tant que la page est visible (Android relâche le verrou en arrière-plan).
  const eveiller = () => {
    if (!document.hidden) navigator.wakeLock?.request("screen").catch(() => {});
  };
  document.addEventListener("visibilitychange", eveiller);
  eveiller();

  function heure() {
    document.getElementById("horloge").textContent =
      new Date().toLocaleTimeString("fr-FR", { hour: "2-digit", minute: "2-digit" });
    setTimeout(heure, 1000);
  }
  heure();

  async function rafraichir() {
    if (formulaire.hidden && !document.hidden) {
      let mesures = {};
      try {
        const reponse = await fetch("/api/capteurs");
        if (reponse.ok) mesures = await reponse.json();
      } catch {
        // PC injoignable : app.js l'annonce, les valeurs sont effacées.
      }
      for (const case_ of document.querySelectorAll("[data-mesure]")) {
        const valeur = mesures[case_.dataset.mesure];
        case_.textContent = valeur == null ? "—" : valeur + case_.dataset.unite;
      }
    }
    setTimeout(rafraichir, 2000);
  }

  rafraichir();
})();
