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

## Push notifications

The API sends pushes itself: Android through Firebase Cloud Messaging, iOS straight to Apple (APNs). There
is **no SDK to download or add**: `expo-notifications` is already in the app. Android needs one Firebase file
in the build; iOS needs no Firebase file at all.

**Firebase (Android)**

1. In the [Firebase console](https://console.firebase.google.com), create a project (for example
   `homebell-staging`). Analytics can stay off.
2. **Add app → Android**, package name exactly `com.neuxplus.homebell.uat`. Download **google-services.json**.
   Skip the "Add Firebase SDK" step: Expo does that part.
3. Give the file to EAS: on [expo.dev](https://expo.dev), open the project, **Project settings →
   Environment variables → Add variables**. Name `GOOGLE_SERVICES_JSON`, type **File** (upload
   `google-services.json`), environment **preview**, visibility **Secret**.

   The UAT builds use the `preview` environment (`eas.json`). An Android UAT build stops with a clear error
   if the variable is missing. Do not commit the file (it is in `.gitignore`).

4. **Project settings → Service accounts → Generate new private key.** This downloads a JSON key: it is a
   secret. Do not upload it to Expo; Expo's "FCM V1 key" setting is not used, because HomeBell does not send
   through Expo's push service.

**Apple (iOS)**

5. In the Apple Developer account, **Keys → +**, tick **Apple Push Notifications service (APNs)**, download
   the `.p8` file (only once) and note its **Key ID** and your **Team ID**.

**Staging server**

6. Copy the two secret files to the server (for example with `scp`), turn each into one line and paste it
   into `~/homebell-staging/.env` (see [`.env.example`](../../infra/staging/.env.example)):

   ```sh
   base64 -w0 firebase-key.json        # → HB_FCM_SERVICE_ACCOUNT_BASE64
   base64 -w0 AuthKey_XXXXXXXXXX.p8    # → HB_APNS_KEY_BASE64, plus HB_APNS_KEY_ID and HB_APNS_TEAM_ID
   ```

   Then delete the copies on the server, restart the API and check it started:

   ```sh
   cd ~/homebell-staging && docker compose up -d api && docker compose logs --tail 50 api
   ```

   A bad Firebase key stops the API at start; a bad APNs key shows an error in the API logs when the push
   worker starts. Both name the setting. A platform left empty only logs its pushes, so Android and iOS can
   go live separately. The API sends to production APNs, which is right for EAS internal and TestFlight builds.

**Check:** build and install the app (above), sign in, close the app, then request a pickup and mark it
from the school portal queue. The phone should get the notification.

## Not in the UAT app yet

- **Paid seats**: the school grants additional-guardian seats for UAT.
- The Maestro flows in `apps/mobile-guardian/e2e/` use the mock data and the real app's ID, so they do not
  run against the UAT app.
