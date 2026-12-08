<p align="center"><a href="README.md">English</a> · <strong>Français</strong></p>

<p align="center">
  <img src="docs/images/rungvault-banner.fr.svg" alt="RungVault : vos programmes, vos versions, votre serveur" width="1200">
</p>

<h1 align="center">RungVault</h1>

<p align="center">
  <strong>Le coffre-fort auto-hébergé pour les sauvegardes d'automatisation industrielle.</strong><br>
  Automates, interfaces opérateur, variateurs et commutateurs gérés, toutes marques confondues.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/statut-en%20conception-f2a900" alt="Statut : en conception">
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-AGPL--3.0-blue" alt="Licence AGPL-3.0"></a>
  <img src="https://img.shields.io/badge/Windows-exe%20local-0078d4" alt="Application Windows locale">
  <img src="https://img.shields.io/badge/serveur-Docker-2496ed" alt="Serveur Docker">
</p>

<p align="center">
  <a href="#fonctionnalités-visées">Fonctionnalités</a> ·
  <a href="#deux-façons-de-lutiliser">Éditions</a> ·
  <a href="#du-terrain-à-lentreprise">Synchronisation</a> ·
  <a href="#compatibilité">Compatibilité</a> ·
  <a href="#feuille-de-route">Feuille de route</a>
</p>

RungVault centralise les programmes et les configurations de vos équipements industriels. Classez-les par client, site, panneau et équipement, conservez chaque version avec son auteur et sa raison de modification, puis retrouvez le bon fichier au moment d'un dépannage.

> [!NOTE]
> **Version 0.4.0.** Le code est maintenant un logiciel libre sous GNU AGPL v3. La 0.3.0 ajoutait un script d'installation qui met Docker en place et une installation client depuis l'image publiée. La 0.2.0 ajoutait les licences (fichiers signés, évaluation de 30 jours, activation en ligne facultative, postes flottants). Première version (0.1.0) : l'application Windows et l'édition Serveur (Docker, ou hôte Linux ou conteneur LXC avec un assistant d'installation) fonctionnent, avec la synchronisation entre installations. Les binaires Windows ne sont pas encore signés et la version a peu servi en conditions réelles : considérez-la comme un logiciel jeune. Ce qui est livré et ce qui ne l'est pas figure dans le [wiki](docs/wiki/Home.md) (en anglais) et la [feuille de route](#feuille-de-route).

![Fenêtre principale de RungVault en français](docs/wiki/images/17-main-fr.png)

## Fonctionnalités visées

| Besoin | Dans RungVault |
| --- | --- |
| **Classer** | Arborescence Client → Site → Zone → Panneau → Équipement, étiquettes et recherche globale |
| **Versionner** | Historique complet, commentaire obligatoire, auteur, date et empreinte SHA-256 |
| **Travailler à plusieurs** | Extraction et archivage (check-out / check-in), verrous, rôles et permissions |
| **Transférer** | Téléversement et téléchargement par glisser-déposer, fichiers multiples et dossiers de projet |
| **Comparer** | Différences entre versions pour les formats texte (L5X, L5K, XML, configurations) |
| **Documenter** | Fiche d'équipement : marque, modèle, numéro de série, firmware, adresse IP, logiciel requis, photos et PDF |
| **Protéger la base** | Sauvegarde et restauration complètes (base et fichiers), planification et vérification d'intégrité |
| **Tracer** | Journal d'audit de toutes les actions |

## Une interface familière

L'interface reprend les repères d'une application Windows classique, dans la version locale comme dans le navigateur.

```text
┌──────────────────────────────────────────────────────────────┐
│ Fichier  Édition  Affichage  Outils  Aide                    │
│ [Nouveau] [Téléverser] [Télécharger] [Extraire] [Archiver]   │
├──────────────────┬───────────────────────────────────────────┤
│ ▾ Client A       │ Nom            Version  Auteur    Date    │
│   ▾ Usine 1      │ Ligne1.ACD     v12      tech1     …       │
│     ▾ Panneau P1 │ HMI_P1.apa     v4       tech1     …       │
│        PLC       ├───────────────────────────────────────────┤
│        HMI       │ [Détails] [Historique] [Documents] [Audit]│
│        Variateur │                                           │
├──────────────────┴───────────────────────────────────────────┤
│ Prêt                                   Utilisateur · v0.1.0  │
└──────────────────────────────────────────────────────────────┘
```

## Deux façons de l'utiliser

| | **RungVault Local** | **RungVault Serveur** |
| --- | --- | --- |
| Pour qui | Un technicien et son portable | Une équipe |
| Installation | Exécutable Windows | Script d'installation (installe Docker), Docker Compose, ou natif Linux / LXC |
| Accès | Fenêtre d'application | Navigateur web |
| Base de données | SQLite | PostgreSQL |
| Hors ligne | Oui | Réseau local suffisant |

### Installer le serveur (Linux)

Sur une machine ou une VM Linux, une seule commande installe tout, y compris Docker s'il manque :

```bash
curl -fsSLO https://github.com/Installation-04/RungVault/releases/latest/download/install-linux.sh
sudo bash install-linux.sh
```

Le script fait partie des fichiers de chaque [version](https://github.com/Installation-04/RungVault/releases/latest) (son empreinte est dans `SHA256SUMS`); lisez-le avant de l'exécuter avec les droits root. Il télécharge l'image Docker publiée, donc aucun code source n'est nécessaire. Pour fixer une version : `sudo bash install-linux.sh --version 0.3.0`. Depuis une copie du code source (développeurs), `sudo scripts/install-linux.sh` compile l'image localement.

L'assistant (français ou anglais) demande le port et, au besoin, un nom de domaine pour le HTTPS automatique, puis démarre le serveur avec Docker Compose. Le port par défaut est le **8741**, peu utilisé par d'autres programmes; changez-le avec `--port`. Dans un conteneur LXC, il propose plutôt une installation native avec `systemd` (`--mode native`). Détails, options sans interaction et désinstallation : [Installation](docs/wiki/Installation.md) (en anglais). La partie Docker de l'installateur a été vérifiée seulement avec `--dry-run` et `shellcheck`; elle n'a pas encore été exécutée de bout en bout sur un démon Docker.

L'exécutable Windows offre deux modes, modifiables en tout temps :

- **Autonome** : toutes les données restent sur le PC.
- **Connecté** : une copie de travail locale se synchronise avec le serveur de l'entreprise.

## Du terrain à l'entreprise

```text
  Technicien A (portable) ──┐
  Technicien B (portable) ──┼──⇄── Serveur RungVault de l'entreprise ──⇄── Ingénierie (web)
  Technicien C (portable) ──┘
```

1. **Avant de partir**, le technicien rend disponibles hors ligne les clients ou les sites dont il a besoin.
2. **Sur le terrain**, il consulte, ajoute et versionne ses sauvegardes sans réseau.
3. **De retour en ligne**, il synchronise; le serveur centralise les nouvelles versions.
4. **L'équipe prend le relais** : un autre technicien ou l'ingénierie récupère la version, la commente, l'approuve ou la retourne.

| Situation | Comportement |
| --- | --- |
| Deux personnes modifient le même programme | Les deux versions sont conservées et le conflit est signalé; rien n'est écrasé |
| Un technicien prend un programme en charge | L'extraction est visible par l'équipe dès la synchronisation |
| Connexion coupée pendant un transfert | Le transfert reprend où il s'était arrêté |
| Passation entre collègues | Note de passation, destinataire et notification |
| Revue par l'ingénierie | États : brouillon, à réviser, approuvée, en production |
| Portable perdu ou départ d'un employé | L'accès de l'appareil est révoqué au serveur; la copie locale est chiffrée |
| Aucun serveur accessible | Export et import d'un paquet chiffré entre deux postes |

## Compatibilité

RungVault accepte **tout type de fichier**. Les formats ci-dessous seront reconnus et classés automatiquement.

| Fabricant | Exemples de formats |
| --- | --- |
| **Allen-Bradley / Rockwell** | `.ACD` `.L5X` `.L5K` `.RSS` `.RSP` `.MER` `.APA` |
| **Siemens** | Archives TIA Portal `.zap*`, projets STEP 7 compressés |
| **Schneider Electric** | `.STU` `.STA` `.ZEF` `.XEF` `.smbp` `.project` |
| **Omron** | `.cxp` `.smc2` |
| **ABB** | Projets Automation Builder, sauvegardes de paramètres Drive Composer |
| **Stratix / commutateurs gérés** | Configurations texte `.cfg` `.txt` |
| **Autres** | Fichier ou dossier compressé, avec métadonnées manuelles |

> [!IMPORTANT]
> Reconnaître un format ne signifie pas lire son contenu. Les formats binaires sont conservés intacts; leur ouverture exige le logiciel du fabricant.

## Feuille de route

- [x] **0.1** : classement, fiches d'équipement, téléversement, téléchargement et versions (y compris modification et suppression logique)
- [x] **0.2** : utilisateurs, rôles, extraction et archivage, audit
- [x] **0.3** : sauvegarde et restauration de la base et des fichiers (l'écran de réglage des sauvegardes planifiées n'est pas fait)
- [x] **0.4** : exécutable Windows et serveur Docker publiés en `v0.1.0` (binaires pas encore signés)
- [x] **0.5** : mode connecté et synchronisation hors ligne : journal des changements, jetons d'appareil, fusion des modifications champ par champ, conflits de version, transferts reprenables, paquets `.rvpack` (les commentaires de revue se synchronisent; passations, notifications et verrous restent sur une seule installation, par conception)
- [x] **0.6** : passation, revue par l'ingénierie et notifications (les commentaires se synchronisent; passations et notifications restent sur l'installation où elles sont faites)
- [x] **0.7** : comparaison des formats texte (comparaison de lignes générique; aucune analyse propre à un format)
- [x] **Licences** (`v0.2.0`) : fichiers de licence signés vérifiés hors ligne, évaluation de 30 jours, plafonds communautaires, activation en ligne facultative, postes flottants (connexions simultanées)
- [x] **Script d'installation du serveur** (`v0.3.0`) : installe Docker au besoin, port 8741 par défaut, installation client depuis l'image publiée (pas encore exécuté de bout en bout sur un démon Docker)
- [x] **Logiciel libre** (`v0.4.0`) : le code est sous GNU AGPL v3; les clés de licence vendent les builds officiels, les mises à jour et le support
- [ ] **1.0** : version stable et documentation complète (à faire : binaires signés, registre de formats : 6 extensions encore non vérifiées)
- [ ] **Après 1.0** : collecte planifiée depuis les équipements (FTP/SFTP, SSH pour les commutateurs), détection des écarts

## Principes

- **Vos données restent chez vous.** Sur votre PC ou sur le serveur de votre entreprise; aucun service infonuagique requis, aucune télémétrie.
- **Les originaux sont intouchables.** Une version archivée n'est jamais modifiée.
- **Aucune écriture vers les équipements.** RungVault archive les fichiers; le chargement dans un équipement se fait avec les outils du fabricant.

## Licence

Logiciel libre sous [GNU AGPL v3](LICENSE) : vous pouvez l'utiliser, l'étudier, le modifier et le partager; si vous offrez une version modifiée à d'autres par le réseau, vous devez publier vos modifications. Une licence commerciale sans ces obligations peut être offerte par le titulaire des droits (voir [NOTICE](NOTICE)). La licence du produit lui-même (évaluation, plafonds communautaires, clés de licence, activation) est décrite dans la page *Licensing* du wiki (en anglais). Les versions jusqu'à la 0.1.0 ont été publiées sous licence MIT.

<sub>RungVault est un projet indépendant, sans affiliation avec les fabricants mentionnés. Les noms de produits et marques appartiennent à leurs propriétaires respectifs.</sub>
