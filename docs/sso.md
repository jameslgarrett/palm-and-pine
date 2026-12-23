# SSO (Google, Microsoft, Apple)

Username/password auth + multi-tenant switching are fully implemented. SSO is **scaffolded** —
the Google and Microsoft handlers are wired and register automatically when you add credentials;
Apple needs one extra package. None can function until you create OAuth apps in each provider.

## How it's wired
- `/auth/providers` returns the providers that have credentials configured → the React login screen
  shows a button per configured provider (and none if unconfigured, which is the current state).
- In `MealPlanner.ApiService/Program.cs`, Google/Microsoft handlers register only when
  `Authentication:{Provider}:ClientId` is present (via user-secrets / env / appsettings).

## Configure (per provider)
Set these (e.g. `dotnet user-secrets` on the ApiService, or env vars):

```
Authentication:Google:ClientId      / Authentication:Google:ClientSecret
Authentication:Microsoft:ClientId   / Authentication:Microsoft:ClientSecret
Authentication:Apple:ClientId       / Authentication:Apple:* (see below)
```

- **Google** — create an OAuth client in Google Cloud Console; redirect URI `https://<host>/signin-google`.
- **Microsoft** — register an app in Entra ID; redirect URI `https://<host>/signin-microsoft`.
- **Apple** — add the `AspNet.Security.OAuth.Apple` package and register a Service ID + a `.p8`
  sign-in key in the Apple Developer portal; Apple's client secret is a short-lived JWT the handler
  generates from your key id + team id + `.p8`. Redirect URI `https://<host>/signin-apple`.

## Remaining work (needs the credentials above to build + test)
The external **challenge → callback → link/create `AppUser` → issue bearer token to the SPA** flow
is not yet implemented (it can't be exercised without a provider app). Add:
1. `GET /auth/external/{provider}` → `ChallengeAsync` with a redirect to the callback.
2. `GET /auth/external/callback` → `SignInManager.ExternalLoginSignInAsync`, create/link the
   `AppUser` (+ a `HouseholdMember` for their tenant) on first login, then issue an Identity bearer
   token and redirect back to the SPA with it. Hand over everything `/auth/login` answers (`accessToken`,
   `refreshToken`, `expiresIn`) and the person's email, and pass them to `startSignIn` in
   `MealPlanner.Web/src/signIn.ts`. With the access token alone the sign-in ends after an hour, because
   there is nothing to renew it with. `/auth/refresh` and signing out then work as they do for a password.
3. For Apple, register the package + `.p8` key as above.

The login UI already renders a button per configured provider pointing at `/auth/external/{provider}`,
so once the callback + token hand-off are added, SSO lights up end to end.
