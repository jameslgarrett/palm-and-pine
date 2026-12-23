#!/bin/sh
# Stands in for the `claude` command in the tests, so planning can be tested without using a subscription. It answers
# like `claude -p "<prompt>" --output-format stream-json`: a dinner for the first day, and a breakfast if asked for one.
day=$(printf '%s\n' "$2" | sed -n 's/.*Week starts \([0-9-]*\).*/\1/p' | head -n 1)
meals="{\"date\":\"$day\",\"slot\":\"Dinner\",\"name\":\"Stand-In Stew\"}"
case "$2" in
  *breakfasts*) meals="$meals,{\"date\":\"$day\",\"slot\":\"Breakfast\",\"name\":\"Stand-In Omelet\"}" ;;
esac
printf '{"type":"result","structured_output":{"meals":[%s]}}\n' "$meals"
