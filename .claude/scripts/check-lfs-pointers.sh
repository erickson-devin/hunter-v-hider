#!/usr/bin/env bash
# Fails if any staged or committed LFS-tracked file is a broken pointer.
# Merge eb016a8 spliced two "oid sha256:" lines into single pointer files, which
# LFS cannot restore and which leaves the working copy silently stale.
# Usage: bash .claude/scripts/check-lfs-pointers.sh [<ref>]   (default: index + HEAD)
set -u
cd "$(git rev-parse --show-toplevel)" || exit 2
ref="${1:-HEAD}"
bad=0

check_blob() { # $1 = label, $2 = blob spec
  local size oids
  size=$(git cat-file -s "$2" 2>/dev/null) || return 0
  # Real pointers are ~130 bytes. Anything large is raw content committed past LFS.
  if [ "$size" -gt 1024 ]; then
    echo "NOT A POINTER ($size bytes): $1"; bad=1; return
  fi
  oids=$(git cat-file -p "$2" | grep -c '^oid sha256:')
  if [ "$oids" -ne 1 ]; then
    echo "BAD POINTER ($oids oid lines): $1"; bad=1
  fi
}

while IFS= read -r f; do
  [ -n "$f" ] || continue
  check_blob "$ref:$f" "$ref:$f"
done < <(git ls-files | git check-attr --stdin filter | sed -n 's/: filter: lfs$//p')

while IFS= read -r f; do
  [ -n "$f" ] || continue
  check_blob "index:$f" ":$f"
done < <(git diff --cached --name-only --diff-filter=ACM | git check-attr --stdin filter | sed -n 's/: filter: lfs$//p')

if [ "$bad" -eq 0 ]; then echo "LFS pointers OK"; fi
exit "$bad"
