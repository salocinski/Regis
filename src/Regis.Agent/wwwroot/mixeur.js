"use strict";

// Mixeur audio. Réutilise `etat`, `formulaire` et `demanderAppairage` de app.js.
(() => {
  const panneau = document.getElementById("mixeur");
  const curseurs = new Map(); // identifiant (null : volume général) → curseur

  function creer(id, nom) {
    const ligne = document.createElement("label");
    const texte = document.createElement("span");
    const champ = document.createElement("input");
    champ.type = "range";
    champ.min = "0";
    champ.max = "100";
    texte.textContent = nom;
    ligne.append(texte, champ);
    panneau.append(ligne);

    const curseur = { ligne, champ, appuye: false, envoi: false, aEnvoyer: null, touche: 0 };
    champ.addEventListener("pointerdown", () => (curseur.appuye = true));
    for (const fin of ["pointerup", "pointercancel"]) {
      champ.addEventListener(fin, () => {
        curseur.appuye = false;
        curseur.touche = Date.now();
      });
    }
    champ.addEventListener("input", () => {
      curseur.touche = Date.now();
      curseur.aEnvoyer = Number(champ.value);
      envoyer(id, nom, curseur);
    });
    curseurs.set(id, curseur);
    return curseur;
  }

  // Une seule requête à la fois par curseur : pendant le glissement, seule la dernière valeur part.
  async function envoyer(id, nom, curseur) {
    if (curseur.envoi) return;
    curseur.envoi = true;
    const url = id === null ? "/api/mixeur/general" : "/api/mixeur/applications/" + encodeURIComponent(id);
    while (curseur.aEnvoyer !== null) {
      const volume = curseur.aEnvoyer;
      curseur.aEnvoyer = null;
      const reponse = await fetch(url, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ volume }),
      }).catch(() => null);
      if (reponse?.status === 401) demanderAppairage();
      else if (!reponse?.ok) etat.textContent = nom + " : échec du réglage";
      await new Promise((suite) => setTimeout(suite, 100));
    }
    curseur.envoi = false;
    curseur.touche = Date.now();
  }

  function afficher({ general, applications }, demande) {
    const liste = general === null ? [] : [{ id: null, nom: "Volume général", volume: general }, ...applications];
    const presents = new Set(liste.map((a) => a.id));
    for (const [id, curseur] of curseurs) {
      if (presents.has(id)) continue;
      curseur.ligne.remove();
      curseurs.delete(id);
    }
    // Les curseurs existants ne sont ni recréés ni déplacés ; celui qu'on manipule n'est pas écrasé.
    for (const { id, nom, volume } of liste) {
      const curseur = curseurs.get(id) ?? creer(id, nom);
      if (!curseur.appuye && !curseur.envoi && curseur.touche < demande) curseur.champ.value = String(volume);
    }
    panneau.hidden = liste.length === 0;
  }

  async function rafraichir() {
    if (!formulaire.hidden) panneau.hidden = true;
    else if (!document.hidden) {
      const demande = Date.now();
      try {
        const reponse = await fetch("/api/mixeur");
        if (reponse.ok) afficher(await reponse.json(), demande);
        else panneau.hidden = true;
      } catch {
        panneau.hidden = true; // PC injoignable : app.js l'annonce.
      }
    }
    setTimeout(rafraichir, 1000);
  }

  rafraichir();
})();
