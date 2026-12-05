# Prompt Claude Code — RungVault

Place `README.md` et `docs/images/rungvault-banner.svg` dans le dépôt, puis colle le bloc ci-dessous dans Claude Code.
Modèles conseillés : Opus 5.5 pour la phase 1, Sonnet 5.5 pour le développement courant.

```
Tu es mon ingénieur principal. On construit RungVault, un logiciel open source (MIT), auto-hébergeable, qui classe et versionne les sauvegardes de programmes et configurations industrielles (PLC, HMI, variateurs, commutateurs gérés comme Stratix). Le principe s'inspire de la catégorie de produits comme FactoryTalk AssetCentre, mais multi-marques et simple.

0. À LIRE D'ABORD
Lis README.md : c'est la vision du produit. Crée CLAUDE.md (conventions) à la fin de la phase 1.

1. CLEAN-ROOM
Ne copie ni ne décompile rien d'un logiciel propriétaire (code, icônes, textes, design). Design et vocabulaire d'interface originaux. Aucun logo de fabricant.

2. DEUX ÉDITIONS, UN SEUL CODE
- Local : exécutable Windows (installateur + version portable), SQLite, fonctionne sans connexion. Deux modes au choix : Autonome (données sur le PC seulement) ou Connecté (copie locale synchronisée avec un serveur d'entreprise).
- Serveur : Docker Compose, PostgreSQL, interface web multi-utilisateur.
Stack par défaut (propose mieux en justifiant) : .NET 10 LTS, ASP.NET Core, EF Core (migrations SQLite et PostgreSQL), React + TypeScript pour l'interface, coquille Windows avec WebView2 qui héberge le serveur sur 127.0.0.1 seulement. Même interface et mêmes règles dans les deux éditions.

3. INTERFACE : APPLICATION WINDOWS CLASSIQUE
Barre de menus, barre d'outils avec icônes et libellés, arborescence à gauche, liste triable et filtrable à droite, panneau de détails à onglets en bas (Détails, Historique, Documents, Audit), barre d'état. Séparateurs redimensionnables, menus contextuels, double-clic, raccourcis clavier, glisser-déposer. Dense, sobre, thèmes clair et sombre. Français (fr-CA, défaut) et anglais, aucune chaîne en dur. Terminologie : « HMI » (jamais « IHM »).

4. MODÈLE DE DONNÉES
- Hiérarchie : Client → Site → Zone → Panneau → Équipement (Zone facultative).
- Types : PLC, HMI, variateur, commutateur géré, autre (types extensibles).
- Équipement : fabricant, modèle, catalogue, numéro de série, firmware, adresse IP, masque, passerelle, VLAN, logiciel et version requis, notes, photos, documents.
- Élément versionné : fichier unique ou dossier de projet (conservé en ZIP avec manifeste).
- Version : numéro, auteur, date, commentaire obligatoire, SHA-256, taille, état (brouillon, validée, en production).
- Extraction/archivage avec verrou, déverrouillage forcé réservé à l'administrateur et audité.
- Registre de formats par fabricant (.ACD .L5X .L5K .RSS .RSP .MER .APA .zap* .STU .STA .ZEF .XEF .smbp .project .cxp .smc2 .cfg, etc.). Vérifie chaque extension dans la documentation publique. Tout format inconnu reste accepté.

5. FICHIERS
- Téléversement et téléchargement par lots, gros fichiers (plusieurs Go) en flux, reprise en cas d'échec.
- Stockage adressé par contenu avec déduplication, derrière une interface abstraite.
- Versions immuables; suppression logique seulement.
- Protection contre le path traversal et les bombes ZIP. Aucun fichier téléversé n'est exécuté.
- Nom d'origine restauré au téléchargement.

6. SAUVEGARDE ET RESTAURATION DE RUNGVAULT
- Archive unique (base + fichiers + manifeste avec empreintes + version du schéma), chiffrement optionnel par mot de passe.
- Manuelle et planifiée, avec rétention.
- Restauration avec validation préalable, confirmation, copie de sécurité avant écrasement.
- Format portable entre l'édition Local et l'édition Serveur (migration SQLite ↔ PostgreSQL).
- Test automatisé : sauvegarder, effacer, restaurer, comparer.

7. SÉCURITÉ
Rôles (administrateur, ingénierie, technicien, lecture seule) et accès limité par client. Mots de passe hachés (Argon2id ou équivalent), limitation des tentatives, piste d'audit en ajout seul. Aucun secret dans le dépôt, aucune télémétrie, aucune dépendance Internet à l'exécution.

8. TRAVAIL TERRAIN ET SYNCHRONISATION (hors ligne d'abord)
Plusieurs techniciens travaillent chez des clients, souvent sans réseau, puis centralisent au serveur de leur entreprise. Ils se passent des dossiers entre eux et avec l'ingénierie.
- Passage Autonome → Connecté sans perte : aperçu de ce qui sera envoyé, détection des doublons (clients, équipements, empreintes), confirmation.
- Profils séparés par serveur : les données d'une entreprise ne partent jamais vers une autre. Un élément peut rester « local seulement ».
- Synchronisation sélective par client/site (« disponible hors ligne »), manuelle ou automatique, en arrière-plan, avec reprise des gros transferts et vérification SHA-256.
- Identifiants globaux (UUIDv7) dès la phase 1, journal des changements, opérations idempotentes. Ne jamais synchroniser en copiant le fichier SQLite.
- Conflits : versions immuables, les deux branches sont conservées, un humain choisit la version courante. Aucun « dernier écrit gagne » sur les fichiers. Écran de résolution pour les métadonnées.
- Extraction hors ligne : verrou non garanti tant que le serveur ne l'a pas confirmé; l'indiquer clairement.
- Passation (destinataire, note, pièces jointes), états brouillon → à réviser → approuvée → en production, commentaires, notifications dans l'app et par courriel (SMTP optionnel).
- Rôles : administrateur, ingénierie (approuve), technicien, lecture seule; accès par client appliqué par le serveur, aussi pendant la synchronisation.
- Connexion en HTTPS seulement (support d'une autorité interne), jeton par appareil révocable, données locales chiffrées, accès hors ligne à durée limitée configurable. À la révocation, l'accès est coupé à la prochaine connexion.
- Paquet chiffré d'export/import (.rvpack) pour échanger sans serveur.
- API de synchronisation versionnée; un client ou un serveur incompatible affiche un message clair.
- Tests automatisés : deux clients et un serveur, coupures réseau, conflits, reprise, révocation.
Ce mode se code après la sauvegarde/restauration, mais le schéma de la phase 1 doit le prévoir.

9. LIMITES
Aucune écriture vers un équipement industriel. Pas de communication avec les équipements avant la 1.0; prévois seulement l'interface d'un futur collecteur en lecture seule (FTP/SFTP, SSH), à tester sans matériel de production.

10. DÉPÔT
README.md (français) à garder à jour et honnête sur ce qui est livré, README.en.md, CONTRIBUTING, SECURITY, CHANGELOG (Keep a Changelog), LICENSE MIT. docs/ sert de wiki. Commits Conventional Commits, SemVer, tags vX.Y.Z. CI GitHub Actions : tests et build Docker sur Linux, build de l'exe sur windows-latest. Releases GitHub avec l'installateur, la version portable et les empreintes. Données de démonstration fictives seulement : jamais de vrais clients, adresses IP ou programmes.

11. MÉTHODE
Phase 1 (mode plan, aucun code) : architecture, schéma complet, maquette de l'écran principal, risques, plan de tests. Attends mon OK.
Phase 2 : squelette, build Docker et exe en CI.
Phase 3 : hiérarchie, équipements, fichiers et versions.
Phase 4 : utilisateurs, extraction/archivage, audit.
Phase 5 : sauvegarde/restauration.
Phase 6 : publication.
Phase 7 : mode connecté et synchronisation.
Phase 8 : passation et revue par l'ingénierie, puis comparaison des formats texte.
Terminé = tests verts, lint propre, doc et CHANGELOG à jour, i18n complète, CI verte. Travaille sur une branche et ouvre une PR. Pose une question seulement si la réponse change la conception.
```
