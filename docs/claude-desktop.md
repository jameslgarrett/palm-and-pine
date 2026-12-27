# Claude Desktop setup (the "brain")

The planning + ordering intelligence runs in **Claude Desktop**, signed in with your own Claude account. Claude Desktop talks to two MCP servers:

1. **`mealplanner`** — our backend (`MealPlanner.Mcp`). Exposes the tools (`get_profile`, `get_meeting_nights`, `get_dinner_guests`, `get_home_bar`, `get_drinkers`, `search_recipes`, `upsert_recipe`, `save_plan`, `build_shopping_list`, `record_order`, `get_pending_camera_items`, …) **and the server-side prompts** `plan-weekly-meals` and `build-order`. The prompts are the "skill" — they live on the server, so updating the workflow means redeploying the backend; nothing to install/update in Claude Desktop.
2. **`playwright`** — the official [`@playwright/mcp`](https://github.com/microsoft/playwright-mcp) server, used to build the cart of an online store interactively.

## Install

You need Node 18 or newer, because Claude Desktop starts a small connector (`mcp-remote`) with `npx`.

1. In the app, open **Household → Claude Desktop** and tap **Make My Key**. If you are in more than one household, switch to
   the right one first: a key opens the household it was made in.
2. Tap **Copy Settings**. Do it now, because the key is shown only once.
3. In Claude Desktop, open **Settings → Developer → Edit Config** and paste it into `claude_desktop_config.json`
   (`~/Library/Application Support/Claude/` on macOS). If the file already lists other servers, add only the `mealplanner`
   part to `mcpServers`.
4. For filling a store cart, add the `playwright` part of
   [`claude-desktop/claude_desktop_config.json`](../claude-desktop/claude_desktop_config.json) too.
5. Restart Claude Desktop. You should see the `mealplanner` prompts (`plan-weekly-meals`, `build-order`) and tools, plus the
   Playwright tools.

The address in it, `http://localhost:5073/mcp`, works on the computer that runs the app. For Claude Desktop on another
computer, set up [remote access](remote-access.md), open the app at its web address there, and copy the settings from that
page. To use two households, make a key in each and give the second part another name, such as `mealplanner-demo`.

## Your key

- Every request needs a key. Without a working one the server answers 401 to everything, also to "which tools are there?".
- The key alone decides which household Claude sees. Nothing else in a request is looked at.
- It is yours: each member makes their own. It can read and change what you can in the household's recipes, plans and
  groceries, so don't share it. Claude Desktop keeps it as plain text in the file above.
- It works until you tap **Replace Key** or **Turn Off Key**, or until you are removed from the household. Each stops it at
  once. Changing your password does not.
- The app keeps only a hash of the key (SHA-256), so a lost key can't be looked up. Replace it.
- One address works without the key: a link from the tool `get_recipe_photo_upload_link`, for sending one photo file to one
  recipe (`/mcp/recipe-photo-uploads/…`). Only a request with a key gets such a link. It takes a photo and shows nothing, runs
  out after 15 minutes, and stops working as soon as the recipe's photo has changed. The app saves nothing for it: the link
  says itself which recipe it is for, sealed so that only the MCP server can make or read one.

## When it doesn't connect

| What the log says | What to do |
| --- | --- |
| `401 Unauthorized` | The key was replaced or turned off, or part of it is missing. Tap **Replace Key** and copy the settings again |
| `fetch failed` | The app isn't running, or Claude Desktop is on another computer |

Claude Desktop's logs are in `~/Library/Logs/Claude/` on macOS.

## Weekly use

- **Plan:** run the `plan-weekly-meals` prompt. Claude reads your profile + meeting nights + recent meals, plans dinners/lunches (and breakfasts if the household plans them), saves recipes, and saves a Draft. It then goes to the household review window (visible in the iPad/phone PWA).
- **Order:** after the review window, run `build-order`. Claude builds the categorized, store-split list, walks the pantry check by zone, tells you what your **Notes for the Planner** say about ordering, then drives Playwright to fill the cart. **You** place the order.

- **A recipe's own photo:** "Use lemon-chicken.jpg as the photo of the lemon chicken." Claude asks
  `get_recipe_photo_upload_link` for a link and sends the file there, for example
  `curl --data-binary @lemon-chicken.jpg "<link>"`. That needs a Claude with a command line, such as Claude Code, which you
  connect with `claude mcp add --transport http mealplanner http://localhost:5073/mcp --header "Authorization: Bearer <your key>"`.
  In a chat, Claude often can't pass a photo you dropped there on to a tool. A program that already holds a small picture
  can pass it to `set_recipe_photo` as base64, and `remove_recipe_photo` brings back the picture from the recipe's web page.
  The user guide has the [limits](user-guide/claude-desktop.md#a-photo-for-a-recipe). Without Claude, the recipe's form in
  the app adds and removes a photo too.

Put what you must not forget when ordering in those notes, under **Household**. For example: "Before ordering, click through our
rewards site. Order one day ahead, so delivery is free."
