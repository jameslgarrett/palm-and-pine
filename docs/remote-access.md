# Remote access (phone, custom subdomains)

The app is **edge-agnostic** — it runs on the LAN as-is. To reach it remotely under
`*.mealplan.<yourdomain>` with one wildcard (so adding a household never needs infra changes),
pick one path. To have it always on, and not on a computer at home, put it [on a server](user-guide/server.md). To only try the app away from home, start with [Option C](#option-c--dev-tunnel-quickest-for-trying-it-out).

An address that starts with `https://` is also what [notifications](user-guide/household.md#notifications) need, and
[shopping without reception](user-guide/groceries.md#without-reception).

## Option A — Cloudflare Tunnel (recommended)
No open ports on the UniFi router, handles a dynamic home IP, free wildcard TLS.
See `deploy/cloudflared-config.example.yml`. One wildcard route covers every tenant subdomain.

## Option B — UniFi port-forward + Caddy
Forward 443 on the UniFi to the Caddy host; Caddy auto-issues wildcard TLS via DNS-01.
See `deploy/Caddyfile`. Requires a dynamic-DNS updater if your home IP changes.

## Option C — Dev tunnel (quickest, for trying it out)
Needs no domain and no change to the router. Aspire starts it together with the app and shows it in the dashboard. Only the
Microsoft or GitHub account that owns the tunnel gets in, and it has to sign in before any page of the app loads.

1. Install Microsoft's tool and sign in once: `brew install --cask devtunnel`, then `devtunnel user login`.
2. Think of a name nobody else will have (lowercase letters, digits and hyphens) and save it:
   ```bash
   aspire secret set DEV_TUNNEL our-own-name --apphost src/MealPlanner.AppHost
   ```
   To keep the address of a tunnel you already have, use its name from `devtunnel list`, without the part after the dot.
3. Start the app as usual. The address is next to `tunnel-web-http` in the dashboard, and stays the same after a restart.

On somebody else's phone, open the address and sign in with the owner's account first, and only then open an
[invitation](user-guide/household.md#let-someone-sign-in). On the way through that sign-in, the invitation can get lost.

Good to know:

- **It is for testing.** Microsoft [says so](https://learn.microsoft.com/azure/developer/dev-tunnels/overview) and gives no
  uptime guarantee. A tunnel that isn't used for 30 days is deleted, and the next one can have another address.
- **It is for the web app.** Claude Desktop can't use it, and a calendar subscription can't either, because it can't sign in to
  the tunnel.
- **Only the copy on the usual port opens it.** A tunnel has one host at a time, so a second copy started with `WEB_PORT`
  leaves it alone.
- **Never allow anonymous access.** The app runs in development mode here, which isn't made for the open internet.
- **To turn it off,** run `aspire secret delete DEV_TUNNEL --apphost src/MealPlanner.AppHost` and restart the app.

## Tell the app its address
While you have the app open at home, it can't tell what its address away from home is. A link you make there for a
[guest](user-guide/household.md#let-a-guest-say-what-they-eat) would start with `http://<computer-name>.local:18115`, which
only opens on your home network. So tell Aspire once, with the address from Option A or B:

```bash
aspire secret set Parameters:remote-address https://dinner.example.com --apphost src/MealPlanner.AppHost
```

Then restart the app. You can also enter it in the dashboard: under **Parameters**, open `remote-address`, tick **Save to user
secrets** and select **Set parameter**, then restart `apiservice`.

From then on these links start with that address, wherever you make them: a guest's link, an
[invitation to sign in](user-guide/household.md#let-someone-sign-in) and a link for a
[forgotten password](user-guide/household.md#if-you-forgot-your-password).

Good to know:

- **It has to be `https`.** `dinner.example.com` is read as `https://dinner.example.com`. An address that starts with `http://`,
  or has a name or password in it, is ignored, and links start as they did before.
- **A dev tunnel's address is no use for guests.** Only the tunnel's owner can open it.
- **The [kitchen link](homeview.md#the-kitchen-link) doesn't use it,** and neither does the calendar of meals under it. They keep
  the address you had open, because the devices that use them are at home.
- **Only the copy on the usual port uses it.** A second copy started with `WEB_PORT` isn't behind that address.
- **To take it back,** run `aspire secret delete Parameters:remote-address --apphost src/MealPlanner.AppHost` and restart the app.

## Which household a request is about
Never the one in the address. The subdomain is only there to be easy to remember.

- **The app and its API** go by the signed-in account: its household, or the one chosen under **Switch Household**. An account
  that is not a member of a household gets nothing.
- **The MCP server** (`/mcp`, for Claude Desktop) goes by the key a member made in **Household → Claude Desktop**. Without a
  working key it answers 401 to everything, except to a link for sending one recipe photo, which only someone with a key
  can get. See [Claude Desktop setup](claude-desktop.md#your-key).
- **Kitchen pages** (`/kitchen/…`) go by the secret in their address. See [Apple HomeView](homeview.md#the-kitchen-link).

Only send these over `https`, as every option here does. A key or a sign-in sent over plain `http` can be read on the way.
