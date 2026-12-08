# Private source, public showcase

> **Note:** the source is now published under the GNU AGPL v3 and the repository stays public, so this showcase setup is optional. It is kept for the case where the source is hidden again (then rewrite the License and About wording first).

The product source is meant to live in a **private** repository. Customers download releases and read the documentation from a small **public showcase** repository. The workflows already support this: they act on the showcase when the repository variable `PUBLIC_REPO` is set, and on this repository when it is not.

## One-time setup

1. Create the public repository (for example `Installation-04/RungVault-releases`) with an initial commit (a README is enough), and create the first page in its **Wiki** tab so that the wiki repository exists. Enable **Issues** on it.
2. Create a fine-grained personal access token limited to that repository, with **Contents: read and write** (the wiki is part of it). Set a long expiry and note the date to renew it.
3. In this repository, **Settings → Secrets and variables → Actions**:
   - secret `PUBLIC_REPO_TOKEN`: the token from step 2;
   - variable `PUBLIC_REPO`: `Installation-04/RungVault-releases`.
4. Run the `wiki` workflow once (Actions → wiki → Run workflow). It publishes the wiki and the showcase README, LICENSE, SECURITY.md, CHANGELOG.md and screenshots.
5. Make this repository private (**Settings → Danger Zone → Change visibility**). Releases, `publish-release` and the wiki now go to the showcase.

## What changes

| Workflow | Without `PUBLIC_REPO` | With `PUBLIC_REPO` |
| --- | --- | --- |
| `wiki` | this repository's wiki | the showcase's wiki and files; links to unpublished files become plain text |
| `release` | draft release here | draft release in the showcase |
| `publish-release` | publishes the draft here | publishes it in the showcase (the tag is created there) |

## Limits to know

- The Docker image (`release.yml`, `docker` job) is still pushed to this repository's GitHub package registry, which is private. To offer it to customers, push it to a public registry or make the package public.
- Private repositories on a free GitHub plan have a monthly allowance of Actions minutes (Windows minutes count double). The CI is heavy (Linux, Windows, end-to-end tests); watch the usage under **Settings → Billing**.
- The wiki of a private repository needs a paid plan, which is why the documentation is published to the showcase.
- Making a repository private does not remove copies that were already cloned or forked, nor the published 0.1.0 release.
- Update the wording of the license and of the About page when the source stops being publicly readable ("source-available" is no longer accurate).
