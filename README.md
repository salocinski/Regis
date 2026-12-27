# Regis

Un « Stream Deck » personnel : un téléphone Android affiche des boutons qui commandent un PC Windows 10.

Une page web, servie en HTTPS sur le réseau local par un agent C# / .NET. Aucune application Android à installer, aucun service externe.

**État :** socle (jalon M1) développé : HTTPS, appairage, grille de boutons, lancement d'une application, d'un fichier ou d'un site. Pas encore essayé sur un vrai téléphone.

## Lancer l'agent

Prérequis : SDK .NET 10, téléphone et PC sur le même réseau Wi-Fi.

```powershell
dotnet run --project src/Regis.Agent -c Release
```

La console affiche l'adresse de la page, le certificat à installer, son empreinte et, tant qu'aucun téléphone n'est appairé, le code d'appairage.

Options (après `--`) : `--appairer`, `--port 8443`, `--ecoute <adresse IP>`, `--dossier <chemin>`.

Les données sont dans `%LOCALAPPDATA%\Regis` (jamais dans le dépôt) : `regis.json`, `regis-ca.crt`, `serveur.pfx` (clé privée, ne pas copier), `appareil.txt`.

## Mise en place (une seule fois)

### 1. Pare-feu du PC

Dans un PowerShell **administrateur** (le réseau Wi-Fi doit être en profil « Privé ») :

```powershell
New-NetFirewallRule -DisplayName "Regis" -Direction Inbound -Protocol TCP -LocalPort 8443 -RemoteAddress LocalSubnet -Profile Private -Action Allow
```

Faire cette commande avant le premier lancement. Si Windows affiche quand même une alerte, ne pas autoriser les réseaux publics. Une alerte annulée par le passé laisse une règle de blocage qui l'emporte : la supprimer dans « Pare-feu Windows avec fonctions avancées ».

Réserver de préférence une adresse IP fixe au PC dans la box (réservation DHCP).

### 2. Certificat sur le téléphone

Au premier lancement, l'agent crée une autorité de certification propre à ce PC et le certificat HTTPS. La clé de l'autorité n'est jamais enregistrée : elle ne peut pas servir à fabriquer d'autres certificats. Le magasin de certificats de Windows n'est pas modifié.

1. Copier `%LOCALAPPDATA%\Regis\regis-ca.crt` sur le téléphone, de préférence par câble USB. À défaut : ouvrir `https://<adresse-du-PC>:8443/regis-ca.crt` et passer l'avertissement.
2. Sur Android : Paramètres > Sécurité > Chiffrement et identifiants > Installer un certificat > **Certificat CA** (les libellés varient selon la version ; chercher « certificat » dans les paramètres). Android refuse l'installation en ouvrant directement le fichier.
3. Vérifier dans « Identifiants de confiance » > « Utilisateur » que l'empreinte SHA-256 est celle affichée sur le PC. **Obligatoire si le fichier a été téléchargé** ; sinon, supprimer le certificat.
4. Ouvrir l'adresse affichée par le PC dans **Chrome** : le cadenas doit apparaître sans avertissement.

L'avertissement d'Android « le réseau peut être surveillé » est normal avec un certificat ajouté à la main.

#### Changement d'adresse

Le certificat vaut pour le nom du PC et ses adresses au moment de sa création (durée : 5 ans). Si l'adresse change (l'agent le signale), arrêter l'agent, supprimer `serveur.pfx` et `regis-ca.crt`, relancer, retirer l'ancien certificat du téléphone et installer le nouveau.

### 3. Appairage

1. Ouvrir la page sur le téléphone.
2. Saisir le code affiché sur le PC (valable 5 minutes, 5 essais, une seule fois).

Un seul téléphone est appairé à la fois. Pour en changer : relancer avec `--appairer` ; le nouveau remplace l'ancien. Téléphone perdu : supprimer `appareil.txt` (effet immédiat).

## Configurer les boutons

Modifier `%LOCALAPPDATA%\Regis\regis.json` (créé avec des exemples). Seul le PC peut le modifier ; la page du téléphone se met à jour en une seconde.

```json
{
  "boutons": [
    { "id": "bloc-notes", "libelle": "Bloc-notes", "icone": "📝", "cible": "notepad.exe" },
    { "id": "notes", "libelle": "Notes", "icone": "📄", "cible": "%USERPROFILE%/Documents/notes.txt" },
    { "id": "site", "libelle": "Site", "icone": "🌐", "cible": "https://example.org" },
    { "id": "micro", "libelle": "Micro", "icone": "🎤", "action": "micro" }
  ]
}
```

- `id` unique et `libelle` obligatoires ; `icone` (un emoji) et `arguments` facultatifs.
- Chaque bouton a soit `cible`, soit `action` : exactement l'un des deux.
- `cible` : application, fichier ou site `http`/`https` ; les autres protocoles sont refusés.
- `action` : commande intégrée. Seule valeur acceptée : `"micro"`.

### Couper le micro

Un `regis.json` déjà créé n'est pas modifié : ajouter soi-même ce bouton dans la liste `boutons` (avec une virgule après le bouton précédent).

```json
{ "id": "micro", "libelle": "Micro", "icone": "🎤", "action": "micro" }
```

Le bouton coupe ou réactive le micro par défaut de Windows et affiche son état en direct, même changé depuis Windows. Le « périphérique de communication par défaut », s'il est différent, n'est pas coupé.

## Spotify

Sous la grille, la page affiche le titre, l'artiste et la pochette du morceau Spotify, avec les boutons précédent, lecture/pause et suivant. L'agent passe par les commandes multimédia de Windows : aucun compte, clé ni service externe, et rien à configurer. Seule l'application Spotify du PC est visée (pas le lecteur web dans un navigateur). Fermée, la page l'indique et grise les boutons.

## Sécurité

- Sans appairage, toute requête `/api` (actions, boutons, canal en direct) est refusée. Restent publics : la page et le certificat de l'autorité (sans clé).
- Le téléphone n'envoie qu'un identifiant de bouton et ne reçoit jamais les cibles.
- Les requêtes qui agissent doivent venir de la page de Regis (contrôle de l'origine, cookie `HttpOnly`, `Secure`, `SameSite=Strict`).
- Une revue de sécurité reste à faire avant un usage courant (jalon M2). Ne pas exposer le port sur Internet.

## Développement

```powershell
dotnet test Regis.slnx
```

Les tests ne lancent aucune application et ne modifient pas le magasin de certificats.

- Besoin, jalons et questions ouvertes : [docs/CADRAGE.md](docs/CADRAGE.md)
- Tableau des tâches : `kanban.html` (cadre ATLAS)

Inspiré de [PhoneBox](https://github.com/ersinkoc/phonebox) (licence MIT) ; aucun code n'en est repris.
