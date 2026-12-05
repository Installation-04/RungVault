# CLAUDE.md : conventions RungVault

Vision du produit : `README.md`. Conception détaillée : `docs/phase-1-conception.md`. Mandat : `CLAUDE_CODE_PROMPT.md`.

## Règles non négociables
- Clean-room : rien copié ni décompilé d'un logiciel propriétaire; aucun logo de fabricant.
- Aucune écriture vers un équipement industriel; aucune communication équipement avant 1.0.
- Aucun secret dans le dépôt, aucune télémétrie, aucune dépendance Internet à l'exécution.
- Versions immuables; suppression logique seulement; jamais de « dernier écrit gagne » sur les fichiers.
- Ne jamais synchroniser en copiant le fichier SQLite.
- Données de démonstration fictives seulement.

## Code
- .NET 10, C# (nullable activé, avertissements = erreurs), EF Core; React + TypeScript strict.
- Identifiants UUIDv7; opérations d'écriture idempotentes (`operation_id`).
- Domaine sans dépendance d'infrastructure; fichiers via `IBlobStore`.
- Tout test d'intégration tourne sur SQLite et PostgreSQL.
- i18n : fr-CA (défaut) et en; aucune chaîne en dur; terminologie « HMI ».

## Dépôt
- Commits Conventional Commits; SemVer; tags `vX.Y.Z`; CHANGELOG Keep a Changelog.
- Branche de travail + PR (brouillon). README honnête sur ce qui est livré.
- Terminé = tests verts, lint propre, doc et CHANGELOG à jour, i18n complète, CI verte.
