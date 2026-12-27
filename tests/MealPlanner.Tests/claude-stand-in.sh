#!/bin/sh
# Stands in for the `claude` command in the tests, so planning can be tested without using a subscription. It answers
# like `claude -p "<prompt>" --output-format stream-json`: a dinner for the first day, and a breakfast if asked for one.
# With "Use http://…" in the last-minute instructions, the dinner comes from that page, as from one that Claude found.
# "Leftovers on Tuesday" makes the dinner one for two people, with amounts, and the next day's lunch its leftovers.
# When the prompt names dinner guests for the first day, the dinner is "Stand-In Feast for N", N being everyone at the table.
# With food to use up, the dinner is another one, made of the first thing on that list.
# "Take your time" makes it think for five seconds first, so that something else can happen while it plans.
# "Pretend to fail" makes it answer the way `claude` does when nobody has signed in to it.
case "$2" in *"Pretend to fail"*) echo '{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}'; exit 1 ;; esac
# A request for drinks gets the same six, whatever the dish, the bar and the table are. It says the bar has every ingredient,
# and that the gin is "London Dry Gin" when the bar lists one. The app has to check all of that itself.
# With "Take your time" in the bar, it thinks for half a minute first.
case "$2" in *"Suggest drinks to go with a dish."*)
  case "$2" in *"Take your time"*) sleep 30 ;; esac
  gin=Gin; case "$2" in *"London Dry Gin"*) gin='London Dry Gin' ;; esac
  # Asked for others than it suggested before, it has one new drink, and repeats one of the old ones all the same.
  case "$2" in *"wants others"*)
    echo '{"type":"result","structured_output":{"drinks":[{"kind":"Cocktail","name":"Gimlet","why":"Sharp and cold, so it wakes up the dish.","ingredients":[{"name":"Gin","have":"'"$gin"'"},{"name":"Lime juice","have":"Lime juice"}],"method":"Shake 2 oz gin with 1 oz lime juice and ice, and strain."},{"kind":"Beer","name":"Pilsner","why":"Crisp and light, so the dish stays in front.","ingredients":[{"name":"Pilsner","have":"Pilsner"}]}]}}'
    exit 0 ;;
  esac
  tr -d '\n' <<JSON
{"type":"result","structured_output":{"drinks":[
{"kind":"Wine","name":"Dry Riesling","best":true,"why":"Its acidity cuts through a rich dish.","ingredients":[{"name":"Dry Riesling","have":"Dry Riesling"}]},
{"kind":"AlcoholFree","name":"Ginger Lime Fizz","why":"Ginger and lime keep the palate fresh.","ingredients":[{"name":"Ginger beer","have":"Ginger beer"},{"name":"Lime","have":"Lime"}],"method":"Pour 6 oz ginger beer over ice and squeeze in half a lime."},
{"kind":"Cocktail","name":"Old Fashioned","why":"Its warmth suits slow-cooked meat.","ingredients":[{"name":"Bourbon","have":"Bourbon"},{"name":"Angostura bitters","have":"Angostura bitters"},{"name":"Sugar cube","have":"Sugar cube"},{"name":"Orange peel","have":"Orange peel"}],"method":"Stir 2 oz bourbon with a sugar cube and 2 dashes of bitters over ice."},
{"kind":"Cocktail","name":"Negroni","why":"Its bitterness stands up to a hearty dish.","ingredients":[{"name":"Gin","have":"$gin"},{"name":"Campari","have":"Campari"},{"name":"Sweet vermouth","have":"Sweet vermouth"}],"method":"Stir 1 oz each of gin, Campari and sweet vermouth over ice."},
{"kind":"Beer","name":"Pilsner","why":"Crisp and light, so the dish stays in front.","ingredients":[{"name":"Pilsner","have":"Pilsner"}]},
{"kind":"Cocktail","name":"Gin and Tonic","why":"Bright and bitter, a clean start.","ingredients":[{"name":"Gin","have":"$gin"},{"name":"Tonic water","have":"Tonic water"},{"name":"Lime","have":"Lime"}],"method":"Pour 2 oz gin and 4 oz tonic water over ice, with a wedge of lime."}
]}}
JSON
  echo; exit 0 ;;
esac
case "$2" in *"Take your time"*) sleep 5 ;; esac
day=$(printf '%s\n' "$2" | sed -n 's/.*Week starts \([0-9-]*\).*/\1/p' | head -n 1)
page=$(printf '%s\n' "$2" | sed -n 's/^IMPORTANT one-off instructions.*Use \(http[^ ]*\).*/\1/p' | head -n 1)
dinner='"name":"Stand-In Stew"'
name='Stand-In Stew'
# With guests on the first day, it is a feast, named for how many the prompt says are at the table.
table=$(printf '%s\n' "$2" | sed -n "s/^- $day ([A-Za-z]*) dinner: .* so \([0-9]*\) people at the table.*/\1/p" | head -n 1)
[ -z "$table" ] || { name="Stand-In Feast for $table"; dinner="\"name\":\"$name\""; }
[ -z "$page" ] || dinner="\"name\":\"Stand-In Dinner From a Page\",\"sourceUrl\":\"$page\""
# A new week starts with the favorite that comes first, unless there is food to use up.
favorite=$(printf '%s\n' "$2" | sed -n "s/^The family's favorites, the ones[^:]*: \([^(;]*\) (.*/\1/p" | head -n 1)
[ -z "$favorite" ] || { name=$favorite; dinner="\"name\":\"$favorite\""; }
food=$(printf '%s\n' "$2" | sed -n 's/^Food in the house to use up first: \([^;(.]*\).*/\1/p' | sed 's/ *$//' | head -n 1)
[ -z "$food" ] || name="Stand-In $food Stew"
[ -z "$food" ] || dinner="\"name\":\"Stand-In $food Stew\",\"ingredients\":[{\"name\":\"$food\",\"amount\":\"1\",\"category\":\"Produce\"},{\"name\":\"Chicken stock\",\"amount\":\"1 qt\",\"category\":\"PantryDry\"}],\"steps\":[\"Simmer everything.\"]"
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
