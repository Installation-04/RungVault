#!/usr/bin/env bash
# Writes SHA256SUMS for every file in the given directory (non-recursive).
set -euo pipefail
cd "${1:?directory}"
rm -f SHA256SUMS
sha256sum $(ls -p | grep -v / | grep -v '^SHA256SUMS$') > SHA256SUMS
cat SHA256SUMS
