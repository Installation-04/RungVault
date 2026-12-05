# Phase 1 : conception

Statut : proposition, en attente d'approbation. Aucun code n'est écrit.

## 1. Décisions d'architecture

**Stack retenue** : celle du mandat, sans changement.

| Couche | Choix | Justification |
| --- | --- | --- |
| Backend | .NET 10 LTS, ASP.NET Core (API REST + OpenAPI) | Un seul code pour Local et Serveur; flux de gros fichiers natifs |
| Données | EF Core; SQLite (Local), PostgreSQL (Serveur) | Deux projets de migrations, une suite de tests exécutée sur les deux |
| Interface | React + TypeScript, Vite, composants maison (pas de kit de design propriétaire) | Look « application Windows » dense; thèmes par variables CSS |
| Coquille Windows | WebView2 qui héberge Kestrel sur 127.0.0.1, port éphémère, jeton de session aléatoire | Aucune exposition réseau; même interface que le web |
| i18n | Fichiers JSON fr-CA / en, clés seulement, test CI qui échoue sur chaîne en dur ou clé manquante | Exigence « aucune chaîne en dur » |
| Hachage | Argon2id (Konscious.Security.Cryptography ou Isopoh, à valider) | Exigence sécurité |

**Alternative écartée** : Tauri/Electron. Le mandat fixe .NET; pas de gain justifiant un second runtime.

### Découpage de la solution

```text
src/
  RungVault.Domain/          entités, règles (états, verrous, conflits), sans dépendance
  RungVault.Application/     cas d'usage, interfaces (IBlobStore, IClock, IMailer, ICollector)
  RungVault.Infrastructure/  EF Core, BlobStore disque, Argon2id, SMTP, ZIP sûr
  RungVault.Infrastructure.Sqlite/  migrations SQLite
  RungVault.Infrastructure.Postgres/ migrations PostgreSQL
  RungVault.Api/             ASP.NET Core, auth, endpoints, API de synchronisation /api/sync/v1
  RungVault.Server/          hôte Docker (Postgres)
  RungVault.Desktop/         coquille WebView2 + hôte local (SQLite) + installateur
  RungVault.Sync/            client et moteur de synchronisation (phase 7)
web/                         React + TypeScript
tests/                       unitaires, intégration (SQLite + Postgres via Testcontainers), e2e, sync
docs/
```

### Principes transversaux

- **Édition = configuration**, pas fork : le même `Api` est composé avec SQLite ou PostgreSQL.
- **Identifiants** : UUIDv7 générés côté client pour toute entité (`Guid.CreateVersion7()`), jamais d'auto-incrément exposé.
- **Journal des changements** (`change_log`) : chaque écriture métier ajoute une ligne (entité, id, opération, horodatage logique, appareil). Base de la synchro et de l'audit.
- **Idempotence** : toute commande d'écriture porte un `operation_id` (UUIDv7); rejouer ne change rien.
- **Stockage de fichiers** : `IBlobStore` (Put/Get/Exists/Delete par SHA-256), implémentation disque `ab/cd/<sha256>`; écriture dans un fichier temporaire puis renommage atomique; déduplication par empreinte. Futur : S3 compatible.
- **Aucune dépendance Internet à l'exécution**; aucun secret dans le dépôt (clé de chiffrement dérivée du mot de passe/DPAPI sur Windows, secrets Docker en serveur).

## 2. Schéma de données

Conventions : clé `id` UUIDv7; `created_at`, `updated_at` en UTC; `deleted_at` pour suppression logique; `origin_device_id` et `row_version` sur les tables synchronisables (colonnes dès la phase 2 pour ne pas migrer plus tard).

### Organisation et hiérarchie

| Table | Colonnes principales |
| --- | --- |
| `client` | id, name, code, notes, local_only (bool), … |
| `site` | id, client_id, name, address, … |
| `zone` | id, site_id, name (facultatif dans la hiérarchie) |
| `panel` | id, site_id, zone_id NULL, name |
| `equipment_type` | id, key, label_fr, label_en, is_builtin (PLC, HMI, VFD, MANAGED_SWITCH, OTHER; extensible) |
| `equipment` | id, panel_id, type_id, name, manufacturer, model, catalog_number, serial_number, firmware, ip, subnet_mask, gateway, vlan, required_software, required_software_version, notes |
| `equipment_attachment` | id, equipment_id, kind (photo / document), blob_sha256, original_name, media_type |

### Fichiers et versions

| Table | Colonnes principales |
| --- | --- |
| `versioned_item` | id, equipment_id, name, kind (file / project_folder), format_id NULL, current_version_id NULL, local_only, locked_by_user_id NULL, locked_at NULL, lock_confirmed (bool) |
| `item_version` | id, item_id, number (monotone par item), parent_version_id NULL, author_id, created_at, comment (NOT NULL), sha256, size_bytes, original_name, state (draft / validated / production; étendu en phase 8), blob_sha256, manifest_json NULL, is_conflict_branch (bool). **Immuable** : aucune mise à jour hors `state` |
| `file_format` | id, extension, manufacturer, family, is_text (comparable), source_url, verified_on |
| `blob` | sha256 PK, size_bytes, ref_count, stored_at (le contenu est dans le BlobStore) |
| `upload_session` | id, user_id, item_id NULL, total_size, received_bytes, expected_sha256, status, expires_at (reprise) |

Dossier de projet : ZIP conservé tel quel, plus `manifest_json` (liste des chemins, tailles, SHA-256 par entrée), calculé à l'ingestion avec les protections de la section 5.

### Utilisateurs, accès, audit

| Table | Colonnes principales |
| --- | --- |
| `app_user` | id, username, display_name, email, password_hash (Argon2id), role (admin / engineering / technician / readonly), is_active, failed_attempts, locked_until |
| `user_client_access` | user_id, client_id (périmètre par client; admin voit tout) |
| `audit_log` | id, at, user_id, device_id, action, entity_type, entity_id, details_json, prev_hash, hash (chaînage SHA-256; ajout seulement, aucun UPDATE/DELETE, privilèges BD et déclencheur) |
| `app_setting` | key, value (ex. durée d'accès hors ligne) |

### Synchronisation et collaboration (prévu dès maintenant, utilisé en phases 7 et 8)

| Table | Colonnes principales |
| --- | --- |
| `device` | id, user_id, name, token_hash, registered_at, last_seen_at, revoked_at, offline_until |
| `server_profile` | id, name, url, ca_certificate NULL, device_token_enc (profil local seulement) |
| `change_log` | seq (BIGINT, curseur de synchro), entity_type, entity_id, op, payload_json, operation_id UNIQUE, device_id, at |
| `sync_scope` | device_id, client_id / site_id (« disponible hors ligne »), mode (manuel / auto) |
| `sync_conflict` | id, entity_type, entity_id, local_payload, remote_payload, status, resolved_by, resolved_at |
| `handover` | id, item_version_id, from_user_id, to_user_id, note, status |
| `handover_attachment` | handover_id, blob_sha256, name |
| `review_comment` | id, item_version_id, author_id, body, at |
| `notification` | id, user_id, kind, entity_ref, read_at, emailed_at |
| `backup_job`, `backup_run` | planification, rétention, résultat, empreinte de l'archive |

### Règles clés

- Une version n'est jamais modifiée ni supprimée physiquement; la suppression logique masque, le blob reste tant qu'une version le référence.
- Verrou : `locked_by_user_id` posé à l'extraction; archivage = nouvelle version + libération. Déverrouillage forcé : admin seulement, écrit dans `audit_log`.
- Conflit de synchro : deux versions de même `parent_version_id` ⇒ les deux sont conservées (`is_conflict_branch`), l'item passe en état « conflit », un humain désigne `current_version_id`.
- Hors ligne : extraction marquée `lock_confirmed = false` jusqu'à confirmation du serveur; l'interface l'affiche clairement.

## 3. Registre de formats

À vérifier contre la documentation publique des fabricants avant la phase 3 (colonne `source_url` et `verified_on` remplies, aucune entrée sans source). Confiance actuelle fondée sur la connaissance générale, **pas encore vérifiée en ligne** :

| Extension | Fabricant / outil | Texte comparable | Confiance |
| --- | --- | --- | --- |
| .ACD | Rockwell Studio 5000 / RSLogix 5000 (projet) | non (binaire) | élevée |
| .L5X | Rockwell, export XML | oui | élevée |
| .L5K | Rockwell, export texte | oui | élevée |
| .RSS | Rockwell RSLogix 500 | non | élevée |
| .RSP | Rockwell RSLogix Micro | non | moyenne |
| .MER | Rockwell FactoryTalk View ME (export d'application) | non | élevée |
| .APA | Rockwell FactoryTalk View Studio (archive d'application) | non | élevée |
| .zap13…zap20 | Siemens TIA Portal (archive de projet) | non | élevée |
| .STU / .STA | Schneider Control Expert (archive / source) | non | élevée |
| .ZEF / .XEF | Schneider Control Expert (export) | .XEF oui (XML) | moyenne |
| .smbp / .project | Schneider Machine Expert Basic / Logic Builder | non / à confirmer | moyenne |
| .cxp / .smc2 | Omron CX-Programmer / Sysmac Studio | non | moyenne |
| .cfg, .txt | Configurations de commutateurs (Stratix/IOS) | oui | élevée |

Tout format inconnu est accepté tel quel (aucun refus par extension).

## 4. Maquette de l'écran principal

```text
┌─ RungVault ─────────────────────────────────────────────────────────────┐
│ Fichier  Édition  Affichage  Outils  Aide                      [Hors ligne]│
│ [⊕ Nouveau] [⇧ Téléverser] [⇩ Télécharger] [⤓ Extraire] [⤒ Archiver] [⟳ Synchroniser]│
│ Recherche globale : [______________]                                        │
├─────────────────┬┬──────────────────────────────────────────────────────┤
│ ▾ Client A      ││ Nom ▲          Version  État       Auteur   Date   Verrou │
│  ▾ Usine 1      ││ Ligne1.ACD     v12      En prod.   tech1    …      —      │
│   ▾ Zone Nord   ││ HMI_P1.apa     v4       Validée    tech2    …      🔒 tech2│
│    ▾ Panneau P1 │├──────────────────────────────────────────────────────┤
│       ▫ PLC-01  ││ [Détails] [Historique] [Documents] [Audit]            │
│       ▫ HMI-01  ││ Fabricant, modèle, catalogue, série, firmware,        │
│       ▫ VFD-01  ││ IP / masque / passerelle / VLAN, logiciel requis…     │
├─────────────────┴┴──────────────────────────────────────────────────────┤
│ Prêt · 3 fichiers sélectionnés                      Utilisateur · v0.1.0 │
└─────────────────────────────────────────────────────────────────────────┘
```

Comportements : séparateurs redimensionnables (positions mémorisées), menu contextuel sur chaque nœud et ligne, double-clic = ouvrir les détails, glisser-déposer de fichiers sur un équipement = téléversement, raccourcis (Ctrl+F recherche, Ctrl+U téléverser, F5 actualiser, Suppr suppression logique), tri et filtre par colonne, thèmes clair/sombre, indicateur de connexion et de verrou non confirmé dans la barre d'état.

## 5. Sécurité et risques

| # | Risque | Mesure |
| --- | --- | --- |
| R1 | Path traversal et bombes ZIP | Noms d'entrées normalisés, rejet de `..`/chemins absolus/liens symboliques; limites de taille décompressée, de nombre d'entrées et de ratio; jamais d'extraction sur disque pour le manifeste (lecture en flux) |
| R2 | Corruption de fichiers volumineux | Flux, écriture temporaire + renommage atomique, SHA-256 vérifié avant validation, reprise par `upload_session` |
| R3 | Corruption SQLite lors de la synchro | Jamais de copie du fichier; synchro par `change_log` et API |
| R4 | Conflits silencieux | Versions immuables, branches conservées, résolution humaine obligatoire |
| R5 | Fuite entre entreprises | Profils séparés par serveur, stockage et jeton isolés par profil; test explicite |
| R6 | Contrôle d'accès contourné par synchro | Filtrage par client côté serveur sur chaque requête de synchro |
| R7 | Appareil perdu | Données locales chiffrées (DPAPI + clé de profil), jeton révocable, expiration hors ligne |
| R8 | Dérive de schéma SQLite ↔ PostgreSQL | Mêmes tests d'intégration sur les deux; types limités au sous-ensemble commun; sauvegarde portable en format neutre (JSON Lines + blobs), pas de dump natif |
| R9 | Altération de l'audit | Chaînage de hachage, privilèges ajout seulement, vérification d'intégrité dans l'interface |
| R10 | Brute-force | Limitation des tentatives, verrouillage temporaire, Argon2id |
| R11 | Dépendances / licences | Dépendances MIT/Apache/BSD seulement, audit automatisé (`dotnet list package --vulnerable`, `npm audit`), SBOM en release |
| R12 | Atteinte à la clean-room | Aucune ressource de fabricant; icônes originales ou sous licence libre (ex. Lucide, ISC) |
| R13 | WebView2 absent | Installateur détecte et propose le runtime évolutif; sinon message clair |
| R14 | Sécurité de l'hôte local | Écoute 127.0.0.1 seulement, jeton de session par lancement, en-tête Host/Origin vérifiés |

## 6. Sauvegarde et restauration

Archive `.rvbackup` : `manifest.json` (version du schéma, édition source, empreintes de chaque entrée), `data/*.jsonl` (export neutre par table), `blobs/` (adressés par SHA-256), chiffrement optionnel AES-256-GCM, clé dérivée du mot de passe par Argon2id. Restauration : validation du manifeste et des empreintes, confirmation, copie de sécurité automatique de l'état courant, puis remplacement transactionnel. Migration SQLite ↔ PostgreSQL = sauvegarde d'un côté, restauration de l'autre.

## 7. Plan de tests

| Niveau | Contenu |
| --- | --- |
| Unitaires | États de version, verrous, règles de conflit, rôles et périmètre client, normalisation des chemins, i18n (clés complètes) |
| Intégration | Mêmes scénarios sur SQLite et PostgreSQL (Testcontainers); migrations appliquées de zéro et depuis la version précédente |
| Fichiers | Flux de plusieurs Go (jeu synthétique généré), reprise après coupure, déduplication, bombes ZIP et traversal avec fichiers piégés |
| Sauvegarde | Sauvegarder, effacer, restaurer, comparer (empreintes et lignes); chiffrée et non chiffrée; SQLite → PostgreSQL et retour |
| Sécurité | Verrouillage après échecs, accès hors périmètre refusé, audit non modifiable, chaîne d'audit vérifiée |
| Synchro (phase 7) | Deux clients + un serveur en processus, coupures réseau simulées, conflits, reprise, révocation, idempotence de rejeu |
| UI | Tests de composants + e2e Playwright (Chromium) en fr-CA et en, thèmes clair/sombre |
| CI | Linux : tests + build Docker; windows-latest : build exe + installateur + version portable; lint (`dotnet format`, ESLint, Prettier); empreintes publiées |

## 8. Plan de livraison

| Phase | Livrable | Version |
| --- | --- | --- |
| 2 | Squelette, CI (tests, Docker, exe), i18n et thèmes de base | 0.0.x |
| 3 | Hiérarchie, équipements, fichiers, versions | 0.1 |
| 4 | Utilisateurs, extraction/archivage, audit | 0.2 |
| 5 | Sauvegarde/restauration | 0.3 |
| 6 | Publication (exe + Docker) | 0.4 |
| 7 | Mode connecté, synchro | 0.5 |
| 8 | Passation, revue, comparaison texte | 0.6–0.7 |

## 9. Questions qui changent la conception

1. **Nom et identité visuelle de l'exe / signature de code** : un certificat de signature est-il prévu? Sans, SmartScreen avertira à l'installation. (N'empêche pas de commencer.)
2. **Taille de fichier visée** : « plusieurs Go » en pratique 2 à 10 Go? Détermine les limites d'upload et le dimensionnement des tests.
3. **Multi-entreprise sur un même serveur** : on suppose un serveur par entreprise (le mandat dit « profils séparés par serveur »). Confirme qu'aucun mode multi-locataire n'est visé.

Valeurs par défaut si pas de réponse : pas de signature au début, tests à 5 Go, un serveur par entreprise.
