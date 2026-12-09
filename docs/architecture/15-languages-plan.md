# Plan 15: Languages (Arabic, Tamil, and more later)

Status: decisions taken (see the end); step 1 built, step 2 next. ADR-0022 (Proposed). This is step 2 of
[plan 13](13-mockup-gap-plan.md).

## Goal

- Every app can show its text in more than one language. English stays the source and the fallback.
- HomeBell adds languages over time. Each school turns on the languages its families need (for example English and
  Arabic, or English and Tamil) in the school portal, and picks the default.
- Each person picks their language from the school's list. The choice is saved on their profile, so it follows them
  to a new phone.
- Before sign-in the app does not know the school. The first screen offers every language HomeBell has, starting
  with the phone's own language, so an older parent can switch to Arabic before typing anything.
- Arabic reads right to left in every app.

## Today

- Screen text is written into the code of each app (very roughly 1,000 or more strings). `packages/copy` holds
  only error messages, labels and date formats, in English.
- Dates use the browser or phone language, not a chosen one.
- `TenantSettings.locale` and `Me.locale` exist but nothing uses them.
- Notification titles and texts are made in English on the server and stored that way. Push text on the lock
  screen comes from the server.
- The app font (Plus Jakarta Sans) has no Arabic or Tamil letters.
- On an Arabic keyboard digits are ٠١٢…; code, phone and OTP fields drop them, so a Saudi parent typing a sign-in
  number fails. Fixed first (step 1).

## How a language is added later

Recommended: **languages ship with the apps** (decision 1). A language is a set of text files in `packages/copy`,
plus a font if needed. Adding one is: translate, review, release. Web apps update at once; the phone app needs a
store release. The school portal then shows it in the list. The files are kept as data, so downloading them from
the server can be added later without rewriting the apps.

## Build order

1. **Foundation** (`packages/copy`). Built 4 December 2026: `src/i18n` (language list, catalogs, `t()`,
   plurals with a fallback for phones without `Intl.PluralRules`, pseudo text, missing-key check), dates in the
   chosen language, keyboard digits read as 0–9 in the parent app, the school portal's phone, sign-in and display
   fields, the owner panel's sign-in, and the server (phone numbers and OTPs must be 0–9; CSV imports are converted).
   Draft languages are offered only in mock and development builds (`showDraftLanguages`).
   The Arabic and Tamil catalogs are drafts. Hermes accepts the Saudi date tag (checked on the Android emulator).
   - One text file per language. English is the source; a missing key falls back to English.
   - Keys are typed from the English file, so a wrong key fails the typecheck.
   - `t(key, values)` with plural rules that work on the phone (Hermes).
   - A language list: code, name in that language, direction (left-to-right or right-to-left), font.
   - Dates and numbers use the chosen language (decision 3 for Saudi dates and digits).
   - Digits from Arabic, Persian and Tamil keyboards are read as 0–9 everywhere a code, phone or OTP is typed,
     in the app and on the server.
   - A test that every language has every key, and a fake "pseudo" language to find text that was missed.
2. **Contract and server**. Built 4 December 2026 (contract 1.9.0):
   - School settings: `languages` (the school's list) and `locale` (its default, one of them). Settings saved before
     this, or by older clients, mean `[locale]`. Each person sees the list on their membership or guardian profile
     (`languages`, `defaultLanguage`).
   - Each person's choice: `Me.preferredLocale`, null until they choose (existing "en" values were the old column
     default and were cleared). Guardians set it with `PATCH /v1/me/profile`, school staff with
     `PATCH /v1/auth/me/language`; the owner panel stays English.
   - Only shipped languages are accepted. Draft (unreviewed) languages are accepted only where `Languages:AllowDrafts`
     is on: Development, the mocks and most tests; production refuses them.
   - Notifications: the server writes the title and body in the recipient's language when it creates the
     notification (their choice if the school offers it, else the school's default; English without a school).
     Older notifications keep their language. Names and phone models are wrapped in Unicode isolates in Arabic so
     they do not scramble the right-to-left text.
   - Server text comes from the `notify` group of the same catalogs: `packages/copy/src/i18n/dotnet.ts` writes
     `Languages.g.cs`, and the copy tests fail when it is out of date (`pnpm --filter @homebell/copy update-server-text`).
3. **Right to left and fonts**. Built 4 December 2026:
   - Web: `DocumentLanguage` (`@homebell/web-core`) sets `lang` and `dir` on the page in the school portal and the TV
     display. Left/right classes in shared and display code became start/end; names on the TV board are in `<bdi>`.
     Phone, numeric and one-time-code fields and `.font-mono` stay left to right.
   - Fonts: Noto Sans Arabic and Noto Sans Tamil (open licence), bundled with the apps, not loaded from Google.
     Web uses `@fontsource-variable`; the parent app uses `@expo-google-fonts` (about 1.4 MB more in the bundle)
     and picks the font by the language's script.
   - Parent app: the saved language (`hb.language`) is applied before the first screen. When the direction must
     change, the app sets it and reloads once; a guard stops a reload loop. `expo-localization` declares en, ar
     and ta for iOS and Android. Text aligns to the start; code and phone fields stay left to right.
     A testing-only language switch is on the developer screen.
   - Not yet checked: the direction switch itself (Expo Go ignores the reload; needs a new native build),
     iOS, and a real phone.
   - Done in step 4: the "close and reopen the app" note; names inserted into Arabic text are isolated; Arabic
     number pairs are written "1/2" (a test stops "1 / 2", which reads "2 / 1"); Arabic line height looked right on
     the welcome and invitation screens; names in school portal tables are in `<bdi>` (step 4.2). Still open:
     checking Tamil button lengths on a device.
4. **Move the text out of the apps**, one app at a time:
   1. Parent app (older users first), with a language switch on the first screen and in Account.
      Built 5 December 2026. Every screen reads its text from the `app` group; status lines are made in the app
      (`statusText`), so the server's English `statusMessage` is no longer shown. The first language is the saved
      choice, else the phone's languages. The switch on the welcome screen offers every shipped language; the one
      in Account offers the languages of the person's schools and saves the choice on the server
      (`PATCH /v1/me/profile`). A choice saved on the server is used on a new phone. Changing language restarts
      the screens (the session stays). A "close and reopen" note shows when the direction did not change.
      Still English on purpose: the developer screen and the mock store sheet.
   2. School portal. Built 5 December 2026. Every page reads its text from the `school` group, and the shared web
      parts (`ui-web`, `web-core`) from the `web` group. Names, classes and notes in tables and lists are in `<bdi>`.
      - Staff language: their saved choice (`PATCH /v1/auth/me/language`) if the school offers it; with no saved
        choice, the one picked in this browser (on the sign-in page) if the school offers it; else the school's
        default. Only a person's own choice is kept in the browser (`hb.language`), so the sign-in page shows it
        next time. A support session keeps its choice in the browser only. The switch sits in the user area and
        hides when the school offers one language.
      - School setting: a Languages card in Settings turns languages on (the last one cannot be turned off) and
        picks the default; turning off the default moves it to the first language left on.
      - Sign-in letters: printed in a language the school picks on the letters page (default: the school's
        default). This differs from the first wording ("the guardian's language"): the contract has no language
        for a guardian who has never signed in, so the school chooses. Each letter carries its own `lang` and `dir`.
        A single letter printed from a guardian's page always uses the school's default.
      - Label groups the portal shows (roles, states, eligibility, sign-in codes, resolutions, pickup actors, cooldown reasons,
        features, limits, audit actions) come from the catalogs. Groups only the owner panel shows stay English.
      - Known gaps: page titles in the browser tab stay English (Next.js metadata); each page load shows English
        for a moment before the language is applied (the server renders English); the audit "reason" column shows
        the stored reason code as is; reasons the server writes into a pickup's history ("No acknowledgment within
        15 minutes") stay English, as the contract has text there, not a code.
   3. TV display. Built 5 December 2026 (contract 1.10.0): the feed's `settings.language` is the school's
      default, and the board uses it; before pairing, the board follows the browser's languages.
   4. Owner panel (decision 4): nothing to do.
      Tests stay in English so the current checks keep working.
   - Shared: contract enum names (`labels`) and error messages now come from the catalogs. In right-to-left
     languages `t()` isolates text values (names, schools), as the server does.
   - Checked on the Android emulator (Expo Go): the welcome screen switches to Arabic. Not yet checked: the
     direction switch (needs a native build), iOS, a real phone, and the signed-in screens on a device.
5. **Arabic and Tamil text**: drafted, marked as not reviewed, then approved by a native speaker (decision 5).
   Nothing unreviewed is shown to real users.

## Decisions for the business

Answered 4 December 2026:

1. A new language ships with the apps (release); server download can come later.
2. The school turns languages on and sets a default; each person picks theirs from that list.
3. Saudi Arabic: Gregorian dates, digits 0–9.
4. The owner panel stays English.

Open: who reviews the Arabic and Tamil text (recommended: a native speaker from the team or the pilot school).
