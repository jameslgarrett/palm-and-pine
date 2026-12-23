#!/usr/bin/env bash
# Builds and checks docs/user-guide. SKILL.md next to this folder explains when to use each command.
#
# docs/user-guide/.built-for records which version of the project the pictures and the text were made for. The version is
# a fingerprint of every file outside docs/user-guide, so any change to the project means a rebuild, while committing the
# guide itself does not.
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
guide=docs/user-guide
stamp=$guide/.built-for

fail() { echo "✗ $*" >&2; exit 1; }

# The fingerprint of a commit or tree.
fingerprint() { git ls-tree -r --full-tree "$1" | awk -F'\t' -v skip="$guide/" 'index($2, skip) != 1' | git hash-object --stdin; }

# The fingerprint of the files as they are now, committed or not. A throwaway index leaves the real one alone.
fingerprint_now() {
  local folder; folder=$(mktemp -d)
  cp "$(git rev-parse --git-path index)" "$folder/index"
  GIT_INDEX_FILE=$folder/index git add -A
  fingerprint "$(GIT_INDEX_FILE=$folder/index git write-tree)"
  rm -rf "$folder"
}

value() { sed -n "s/^$1: //p"; }

capture() {
  local before; before=$(fingerprint_now)
  # dotnet test hides the reason for a failure unless the output is detailed.
  CAPTURE_GUIDE=1 dotnet test --project tests/MealPlanner.Tests --explicit only --filter-class MealPlanner.Tests.GuideScreenshots --output Detailed \
    || fail "The pictures could not be taken. The error is above."
  [ "$before" = "$(fingerprint_now)" ] || fail "Files changed while the pictures were being taken. Run capture again."
  echo "captured: $before" > "$stamp"
  echo "✓ $(ls $guide/images | wc -l | tr -d ' ') pictures in $guide/images. Next: update the text, then run: guide.sh finish"
}

# Everything that can be checked without reading: links, pictures, and that no screen or resource was left out.
problems() {
  local file target name chapter
  for file in "$guide"/*.md; do
    { grep -oE '\]\([^)#]+' "$file" | sed 's/^](//'; grep -oE 'src="[^"]+' "$file" | sed 's/^src="//'; } | grep -vE '^[a-z]+:' | sort -u | while read -r target; do
      [ -e "$guide/$target" ] || echo "$file links to $target, which does not exist"
    done
    chapter=$(basename "$file")
    [ "$chapter" = README.md ] || grep -qF "($chapter)" "$guide/README.md" || echo "README.md does not link to $chapter"
  done
  for file in "$guide"/images/*; do
    grep -qE "[(\"]images/$(basename "$file")[)\"]" "$guide"/*.md || echo "No chapter shows images/$(basename "$file")"
  done
  sed -nE "s/.*path: '\/?([^':]*[^':\/])(\/:[a-z]+)?'.*/\1/p" src/MealPlanner.Web/src/main.tsx | while read -r name; do
    grep -qF "\`/$name" "$guide"/*.md || echo "No chapter mentions the screen at \`/$name\`"
  done
  sed -nE 's/.*\.Add[A-Za-z]+\("([a-z0-9-]+)".*/\1/p' src/MealPlanner.AppHost/AppHost.cs | while read -r name; do
    grep -qF "\`$name\`" "$guide"/*.md || echo "No chapter mentions the Aspire resource \`$name\`"
  done
}

finish() {
  local now found; now=$(fingerprint_now)
  [ -f "$stamp" ] && [ "$(value captured < "$stamp")" = "$now" ] || fail "The project changed since the pictures were taken. Run: guide.sh capture"
  found=$(problems)
  [ -z "$found" ] || { echo "$found" >&2; fail "Fix these, then run finish again."; }
  printf 'captured: %s\nguide: %s\n' "$now" "$now" > "$stamp"
  echo "✓ The guide is complete. Commit $guide with the change it describes."
}

# Is the guide inside a commit or tree built for exactly what is in it? Used before merging and on pull requests.
check() {
  local built; built=$(git show "$1:$stamp" 2>/dev/null | value guide || true)
  [ -n "$built" ] || fail "There is no finished user guide."
  [ "$built" = "$(fingerprint "$1")" ] || fail "The user guide was built for an earlier version of the project."
  echo "✓ The user guide matches the project."
}

# What changed since the guide was last finished, to know where to read most closely.
changes() {
  local last; last=$(git log -1 --format=%h -- "$stamp")
  [ -n "$last" ] || { echo "The guide has never been built. Write every chapter."; return; }
  echo "Since the last guide ($last):"
  git log --oneline "$last"..HEAD
  git diff --stat "$last" -- . ":!$guide"
  git ls-files --others --exclude-standard -- . ":!$guide" | sed 's/^/ new: /'
}

case "${1:-}" in
  changes|capture|finish) "$1" ;;
  check) check "${2:-HEAD}" ;;
  *) echo "Usage: guide.sh changes | capture | finish | check [commit]" >&2; exit 2 ;;
esac
