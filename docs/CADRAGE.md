# Cadrage — Regis

Dernière mise à jour : 2026-12-25

## Besoin

- **Problème** : pas de Stream Deck aujourd'hui ; pouvoir lancer n'importe quelle action par un bouton sur un écran complémentaire.
- **Utilisateur** : le propriétaire seul (usage personnel).
- **Forme** : sa propre version, inspirée de https://github.com/ersinkoc/phonebox (décidé le 2026-12-25).
- **Matériel** : téléphone Android comme écran à boutons ; PC sous Windows 10.
- **Réussite de la première version** : lancer une application du PC depuis Regis et gérer le volume.

## Contraintes

- Langue de travail : français (code, commentaires, commits, documentation).
- Projet suivi par ATLAS (voir `AGENTS.md`).
- PC sous Windows 10 ; téléphone Android (version à préciser).
- Aucune échéance.
- Pile validée le 2026-12-25 : page web dans le navigateur du téléphone, agent PC en C# / .NET, Wi-Fi en HTTPS (décidé le 2026-12-25).
- Budget : à définir.

## À implémenter

Règle : après M1, les éléments d'un même jalon sont indépendants entre eux, sauf mention contraire.

### M1 — Fondations (bloque tout le reste)

1. HTTPS et certificat sur le téléphone (à valider en premier : principal risque technique).
2. Agent PC en C# / .NET servant la page web (pas d'application Android).
3. Appairage : seul le téléphone du propriétaire peut agir.
4. Fichier de configuration des boutons (ajout sans nouvelle version ; seul le PC le modifie).
5. Grille de boutons avec icône et libellé.
6. Canal en direct PC → téléphone, retour visuel et vibration.
7. Lancer une application, un fichier ou un site (http/https).

Validation : un appui lance une application ; un appareil non appairé est refusé.

### M2 — Version 1.0

- Raccourcis clavier, dont la capture d'écran.
- Volume général et curseur par application active.
- Micro : couper, avec état en direct.
- Musique : commandes de lecture, titre et pochette Spotify, état en direct (commandes multimédia de Windows).
- Revue de sécurité (en dernier, avant usage courant).

Validation : lancer une application et gérer le volume depuis le téléphone ; aucun problème grave ouvert.

### M3 — Après la version 1.0

- Plusieurs pages avec balayage.
- Macros (« mode travail »).
- Bascule casque/enceintes.
- Écran toujours allumé, horloge au repos.
- Thèmes et couleurs par bouton.
- Changement de page selon l'application active (après les pages).
- Éditeur visuel, avec liste des applications du menu Démarrer (après les pages).
- Utilisation du CPU, du GPU et de la RAM en pourcentage.

### Réglage du téléphone (manuel)

- Options pour les développeurs : « Rester activé » pendant la charge.

## À reporter

- Scripts PowerShell (mis de côté).
- Suivi et autorisations Claude Code (rien pour le moment).
- OBS.
- Mesures de température.
- Domotique (Home Assistant).
- Liaison USB en plus du Wi-Fi.

## Propositions de l'agent

- **P10** — Ouvrir un dossier.
- **P13** — Alimentation : verrouiller, mettre en veille, éteindre (avec confirmation).

PhoneBox (licence MIT) sert de référence ; tout code repris conserve la notice de licence.

## Questions ouvertes

1. Version d'Android du téléphone ?
