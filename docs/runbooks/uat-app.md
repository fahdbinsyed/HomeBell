# The HomeBell UAT app

Testers use a separate app, **HomeBell UAT** (`com.neuxplus.homebell.uat`), built from the same code with
`APP_VARIANT=uat` (`apps/mobile-guardian/app.config.js`). It talks only to the staging API, opens links
from the staging link host, and can sit next to the real HomeBell app on the same phone.

| Platform | How testers get it                            | Needs                                                                                            |
| -------- | --------------------------------------------- | ------------------------------------------------------------------------------------------------ |
| Android  | An install link from EAS (APK, no Play Store) | An Expo account                                                                                  |
| iOS      | TestFlight                                    | Apple Developer Program (organisation), an App Store Connect app for `com.neuxplus.homebell.uat` |

Builds run on Expo's build service (EAS) from your computer. Nothing here runs in GitHub Actions.

## One-time setup

1. **Staging is running** with a fifth host name, `HB_LINK_HOST` (for example `links.staging.<domain>`),
   pointing at the staging server ([staging.md](staging.md)).
2. **Expo:** install the EAS command line (`npm install -g eas-cli`), run `eas login`, then `eas init` in
   `apps/mobile-guardian`. `eas init` writes the project ID into `app.json`; commit that change.
3. **Build settings:** add the two values the UAT app is built with to `eas.json`, under `build.uat.env`
   next to `APP_VARIANT`, and commit them. They are not secret.

   | Name               | Example                           |
   | ------------------ | --------------------------------- |
   | `HB_UAT_API_URL`   | `https://api.staging.example.com` |
   | `HB_UAT_LINK_HOST` | `links.staging.example.com`       |

   A UAT build stops with a clear error if either is missing.

4. **Apple:** create the App Store Connect app for `com.neuxplus.homebell.uat` and note your **Team ID**
   (Membership details). EAS creates the signing certificate and the Associated Domains capability.

## Build and share

```sh
cd apps/mobile-guardian
eas build -p android --profile uat-android   # prints an install link for testers
eas build -p ios --profile uat-ios
eas submit -p ios --profile uat-ios          # uploads to TestFlight; add testers in App Store Connect
```

## Make the links open the app

School letters, QR codes and invitations link to `https://<HB_LINK_HOST>/sign-in#…` and `/invite/…`. The
staging server publishes the two files phones check before opening those links in the app. Set them after
the **first** builds, because the Android signing key only exists once EAS has built the app:

1. `eas credentials -p android`, profile `uat-android`: copy the **SHA-256 fingerprint** (`AA:BB:…`).
2. In the server's `.env`:
   - `HB_ANDROID_CERT_SHA256=` the fingerprint
   - `HB_IOS_APP_ID=<Team ID>.com.neuxplus.homebell.uat`
3. `docker compose up -d caddy`, then check both files:
   - `https://<HB_LINK_HOST>/.well-known/assetlinks.json`
   - `https://<HB_LINK_HOST>/.well-known/apple-app-site-association`

   Each must answer 200 with JSON, without a redirect.

4. **Install the app after step 3.** Android checks the link at install time, so reinstall after any change
   (`adb shell pm get-app-links com.neuxplus.homebell.uat` shows `verified`). iOS reads the file through
   Apple's servers, so a change can take a while to reach phones.

Check on a phone: send yourself a sign-in link from the school portal and tap it in a messaging app. It
should open HomeBell UAT. If it opens the browser, the page there explains what to do. The code after `#`
never reaches the server, in the app or in the browser.

## Not in the UAT app yet

- **Push notifications** (UAT phase 3): pickups update while the app is open, but nothing arrives while it
  is closed.
- **Paid seats**: the school grants additional-guardian seats for UAT.
- The Maestro flows in `apps/mobile-guardian/e2e/` use the mock data and the real app's ID, so they do not
  run against the UAT app.
