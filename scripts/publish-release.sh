#!/usr/bin/env bash
# Publishes the DRAFT GitHub release for a version, after checking that it has the expected files.
# Run it yourself, signed in with the GitHub CLI (gh auth login) as someone who may edit releases:
#   scripts/publish-release.sh 0.1.0
# Publishing creates the tag vX.Y.Z on the release's commit and makes the files public.
set -Eeuo pipefail
version=${1:?usage: scripts/publish-release.sh X.Y.Z[-rc.N]}
tag="v$version"
repo=${RELEASE_REPO:-${GITHUB_REPOSITORY:-$(gh repo view --json nameWithOwner -q .nameWithOwner)}}

all=$(gh api "repos/$repo/releases" --paginate --jq ".[] | select(.tag_name==\"$tag\")" | jq -s '.')
[ "$(jq length <<<"$all")" -gt 0 ] || { echo "No release found for $tag. Push the branch release/$tag first." >&2; exit 1; }
jq -e 'any(.[]; .draft == false)' <<<"$all" >/dev/null && { echo "$tag is already published." >&2; exit 1; }
# Several drafts for one tag (a branch pushed twice): publish the most recent one and say so.
[ "$(jq length <<<"$all")" -gt 1 ] && echo "Warning: several drafts exist for $tag; publishing the most recent one." >&2
json=$(jq 'sort_by(.created_at) | last' <<<"$all")

names=$(jq -r '.assets[].name' <<<"$json")
for f in "RungVault-$version-win-x64-setup.exe" "RungVault-$version-win-x64-portable.zip" RungVault-linux-x64.tar.gz RungVault-linux-arm64.tar.gz SHA256SUMS; do
  grep -qx "$f" <<<"$names" || { echo "Missing file in the draft: $f" >&2; exit 1; }
done

echo "Publishing $tag ($(jq -r .target_commitish <<<"$json"))"
case "$version" in *-*) pre=true;; *) pre=false;; esac
gh api -X PATCH "repos/$repo/releases/$(jq -r .id <<<"$json")" -F draft=false -F prerelease=$pre --jq .html_url
