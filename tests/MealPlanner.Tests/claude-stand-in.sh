#!/bin/sh
# Stands in for the `claude` command in the tests, so planning can be tested without using a subscription. It answers
# like `claude -p "<prompt>" --output-format stream-json`: a dinner for the first day, and a breakfast if asked for one.
# With "Use http://…" in the last-minute instructions, the dinner comes from that page, as from one that Claude found.
# "Leftovers on Tuesday" makes the dinner one for two people, with amounts, and the next day's lunch its leftovers.
# When the prompt names dinner guests for the first day, the dinner is "Stand-In Feast for N", N being everyone at the table.
# With food to use up, the dinner is another one, made of the first thing on that list.
# "Pretend to fail" makes it answer the way `claude` does when nobody has signed in to it.
case "$2" in *"Pretend to fail"*) echo '{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}'; exit 1 ;; esac
day=$(printf '%s\n' "$2" | sed -n 's/.*Week starts \([0-9-]*\).*/\1/p' | head -n 1)
page=$(printf '%s\n' "$2" | sed -n 's/^IMPORTANT one-off instructions.*Use \(http[^ ]*\).*/\1/p' | head -n 1)
dinner='"name":"Stand-In Stew"'
name='Stand-In Stew'
# With guests on the first day, it is a feast, named for how many the prompt says are at the table.
table=$(printf '%s\n' "$2" | sed -n "s/^- $day ([A-Za-z]*) dinner: .* so \([0-9]*\) people at the table.*/\1/p" | head -n 1)
[ -z "$table" ] || { name="Stand-In Feast for $table"; dinner="\"name\":\"$name\""; }
[ -z "$page" ] || dinner="\"name\":\"Stand-In Dinner From a Page\",\"sourceUrl\":\"$page\""
food=$(printf '%s\n' "$2" | sed -n 's/^Food in the house to use up first: \([^;(.]*\).*/\1/p' | sed 's/ *$//' | head -n 1)
[ -z "$food" ] || name="Stand-In $food Stew"
[ -z "$food" ] || dinner="\"name\":\"Stand-In $food Stew\",\"ingredients\":[{\"name\":\"$food\",\"amount\":\"1\",\"category\":\"Produce\"},{\"name\":\"Stock\",\"amount\":\"1 qt\",\"category\":\"PantryDry\"}],\"steps\":[\"Simmer everything.\"]"
leftovers=
case "$2" in *"Leftovers on Tuesday"*)
  tuesday=$(printf '%s\n' "$2" | sed -n 's/^- \([0-9-]*\) (Tuesday).*/\1/p' | head -n 1)
  dinner="$dinner,\"servings\":2,\"ingredients\":[{\"name\":\"Carrots\",\"amount\":\"1 lb\",\"category\":\"Produce\"},{\"name\":\"Bay leaves\",\"amount\":\"2-3\",\"category\":\"SpicesSeasonings\"}],\"steps\":[\"Simmer 1 lb carrots with 2-3 bay leaves.\"]"
  leftovers=",{\"date\":\"$tuesday\",\"slot\":\"Lunch\",\"name\":\"$name\",\"leftoverOf\":\"$name\"}" ;;
esac
# The first day is an easy night when the household's calendar says that its evening is busy.
printf '%s\n' "$2" | grep -q "^Evening-meeting nights this week.*$day" && dinner="$dinner,\"isEasyNight\":true"
meals="{\"date\":\"$day\",\"slot\":\"Dinner\",$dinner}$leftovers"
case "$2" in
  *breakfasts*) meals="$meals,{\"date\":\"$day\",\"slot\":\"Breakfast\",\"name\":\"Stand-In Omelet\"}" ;;
esac
printf '{"type":"result","structured_output":{"meals":[%s]}}\n' "$meals"
