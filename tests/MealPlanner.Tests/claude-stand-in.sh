#!/bin/sh
# Stands in for the `claude` command in the tests, so planning can be tested without using a subscription. It answers
# like `claude -p "<prompt>" --output-format stream-json`: a dinner for the first day, and a breakfast if asked for one.
# With "Use http://…" in the last-minute instructions, the dinner comes from that page, as from one that Claude found.
# "Pretend to fail" makes it answer the way `claude` does when nobody has signed in to it.
case "$2" in *"Pretend to fail"*) echo '{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}'; exit 1 ;; esac
day=$(printf '%s\n' "$2" | sed -n 's/.*Week starts \([0-9-]*\).*/\1/p' | head -n 1)
page=$(printf '%s\n' "$2" | sed -n 's/^IMPORTANT one-off instructions.*Use \(http[^ ]*\).*/\1/p' | head -n 1)
dinner='"name":"Stand-In Stew"'
[ -z "$page" ] || dinner="\"name\":\"Stand-In Dinner From a Page\",\"sourceUrl\":\"$page\""
meals="{\"date\":\"$day\",\"slot\":\"Dinner\",$dinner}"
case "$2" in
  *breakfasts*) meals="$meals,{\"date\":\"$day\",\"slot\":\"Breakfast\",\"name\":\"Stand-In Omelet\"}" ;;
esac
printf '{"type":"result","structured_output":{"meals":[%s]}}\n' "$meals"
