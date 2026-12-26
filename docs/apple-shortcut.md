# Apple Shortcut — voice & camera inventory intake

Both inputs land in one place via `POST /api/needed-items` on the backend. No app to build.

The address below is the app's own. At home that is `http://<computer-name>.local:18115`, with the same paths.

## First, in both shortcuts: sign in
Only members can add to a household's list, so each shortcut signs in before it sends anything.

1. Action: **Get Contents of URL**
   - URL: `https://home.mealplan.<yourdomain>/auth/login`
   - Method: `POST`, Request Body (JSON): `{ "email": "<your email>", "password": "<your password>" }`
2. Action: **Get Dictionary Value** → **Value** for `accessToken` in **Contents of URL**.

Every later **Get Contents of URL** then needs the header `Authorization` with the text `Bearer ` (and a space) followed by that
**Dictionary Value**. If your account is in more than one household, also add `X-Active-Tenant: home` to say which one;
without it the first by name is used.

The shortcut holds your password. Don't share it or its iCloud link, and update it when you change your password.

An older shortcut that sends `X-Tenant` and does not sign in is refused (401).

## Shortcut 1 — "Add to groceries" (voice)
1. New Shortcut → accepts text/spoken input ("Hey Siri, add eggs to groceries").
2. Sign in, as above.
3. Action: **Get Contents of URL**
   - URL: `https://home.mealplan.<yourdomain>/api/needed-items`
   - Method: `POST`, Headers: `Authorization` as above
   - Request Body (JSON): `{ "name": "<Shortcut Input>", "source": "Voice" }`

## Shortcut 2 — counter iPad "snap to add" (camera)
1. Sign in, as above, then action: **Take Photo** (or **Scan barcode**).
2. **Barcode-first:** if a barcode is read, POST `{ "name": "<barcode>", "source": "CameraBarcode", "rawCapture": "<barcode>" }`.
3. **Photo fallback:** upload/encode the photo reference and POST `{ "name": "(photo)", "source": "CameraPhoto", "rawCapture": "<ref>" }`.
   These land as **pending camera items** and are resolved into named items inside the
   Claude Desktop planning session via the `get_pending_camera_items` tool.

## How an item leaves the list
An item joins the grocery list of the next week by itself, and is on one week's list at a time. It leaves when
someone ticks it off in **Groceries** or **Order**, removes it from the list, or when Claude records an order that bought it (`record_order`). Until then it moves on
to the next list once its week has begun. A photo has a line of its own, `(photo)`, which works the same way.

Starting an order run does not count: live checkout is off, so a run buys nothing.

Pin Shortcut 2 full-screen on the counter iPad; Shortcut 1 is voice via HomePod/Siri.
