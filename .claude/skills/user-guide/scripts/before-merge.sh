#!/usr/bin/env bash
# Claude Code runs this before every shell command (see .claude/settings.json). It lets everything through except merging
# a pull request whose user guide is out of date, and then tells Claude to rebuild the guide first.
set -uo pipefail

input=$(cat)
command=$(jq -r '.tool_input.command // empty' <<< "$input")
start='(^|[;&|(])[[:space:]]*([A-Za-z_][A-Za-z_0-9]*=[^[:space:]]*[[:space:]]+)*gh[[:space:]]+'
if grep -qE "${start}pr[[:space:]]+merge([[:space:]]|$)" <<< "$command"; then
  arguments=$(sed -nE 's/.*gh[[:space:]]+pr[[:space:]]+merge//p' <<< "$command" | head -1)
elif grep -qE "${start}api[[:space:]].*pulls/[0-9]+/merge" <<< "$command"; then
  arguments=$(grep -oE 'pulls/[0-9]+/merge' <<< "$command" | grep -oE '[0-9]+' | head -1)
else
  exit 0
fi

deny() {
  jq -n --arg reason "$1 Every merge in this project needs a complete user guide built for exactly what is being merged. Use the user-guide skill on the pull request's branch, commit docs/user-guide, push, then merge again." \
    '{hookSpecificOutput: {hookEventName: "PreToolUse", permissionDecision: "deny", permissionDecisionReason: $reason}}'
  exit 0
}

cd "$(jq -r '.cwd // "."' <<< "$input")" 2>/dev/null || cd "$CLAUDE_PROJECT_DIR" || deny "The project folder was not found."
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

# The pull request named in the command: a number, a link, or a branch right after "merge". None means the current branch's.
selector=$(grep -oE 'https://[^[:space:]]+/pull/[0-9]+|(^|[[:space:]])[0-9]+([[:space:];&|)]|$)' <<< "$arguments" | head -1 | tr -d ' ;&|)')
[ -n "$selector" ] || selector=$(sed -nE 's/^[[:space:]]+([A-Za-z0-9][^[:space:];&|)]*).*/\1/p' <<< "$arguments")
repo=$(sed -nE 's/.*(-R|--repo)[[:space:]=]+([^[:space:];&|)]+).*/\2/p; s/.*repos\/([^/]+\/[^/]+)\/pulls\/.*/\1/p' <<< "$command" | head -1)
pr=$(gh pr view ${selector:+"$selector"} ${repo:+--repo "$repo"} --json number,url,headRefOid,baseRefName 2>&1) || deny "The pull request could not be read: $pr"
ours=$(gh repo view --json url --jq .url 2>/dev/null) || deny "This project's repository could not be read."
[[ "$(jq -r .url <<< "$pr")" == "$ours"/pull/* ]] || exit 0   # another repository's pull request
number=$(jq -r .number <<< "$pr"); head=$(jq -r .headRefOid <<< "$pr"); base=$(jq -r .baseRefName <<< "$pr")

git fetch --quiet origin "$base" "refs/pull/$number/head" 2>/dev/null || deny "Pull request $number could not be fetched."
merged=$(git merge-tree --write-tree "origin/$base" "$head" 2>/dev/null | head -1; exit "${PIPESTATUS[0]}") || deny "Pull request $number conflicts with $base."
result=$("$here/guide.sh" check "$merged" 2>&1) || deny "Pull request $number: ${result#✗ }"
exit 0
