# Mockup gap plan

Compares the "HomeBell MVP Mockup" (received November 2026) with the code on `phases-3-8-server`.
The mockup has 31 Saudi screens (English, with Arabic right-to-left versions) and an India edition that has
the same screens except Sections, plus a Tamil home screen.

**Step 1 is the redesign**: make the existing screens match the mockup. Missing features follow, contract
first (ADR-0004).

## What "matches the mockup" means

Same layout, spacing, colours, type, corner radius, icons and wording, taken from the mockup's CSS values and
checked side by side at its sizes (390×844 phone, 1440 web, 1280×720 TV). Live data and native font rendering
never give identical pixels. Where the mockup shows data the API does not have, the part is left out; a
real screen never shows sample data.

Order: Saudi English, then Arabic right-to-left, then India with Tamil.

## Gap per screen

Gap: **Style** = restyle only. **Data** = the API lacks a field shown. **Feature** = needs a new module or
contract. **Decision** = needs a business answer (numbers refer to the list below).

### Parent app (`apps/mobile-guardian/src/app`)

| Mockup screen            | Today                             | Gap                  | Missing                                                                                         |
| ------------------------ | --------------------------------- | -------------------- | ----------------------------------------------------------------------------------------------- |
| 1 Login & OTP            | `(auth)/welcome,phone,verify`     | Style, Decision 5    | Language switch, country-code box, consent tick. Mockup omits "I have an invitation code"; keep |
| 2 Home                   | `(tabs)/home`                     | Style, Data, Feature | Greeting, child avatars: style. Exit time, gate, way home, attendance pill: no API              |
| 3 Pickup status          | `pickup/[requestId]`              | Style, Data          | Gate and campus on the timeline                                                                 |
| 3b Several children      | `request`                         | Style, Data          | Exit time, gate, campus per child                                                               |
| 4 Report absence         | none                              | Feature (Attendance) | Everything                                                                                      |
| 5 Way home today         | none                              | Feature (Transport)  | Everything                                                                                      |
| 6 Notifications (Inbox)  | `(tabs)/alerts`                   | Style                | Tags for new event types arrive with their features                                             |
| 7 Home in Tamil          | none                              | Feature (Languages)  | Translation and fonts                                                                           |
| 8 Guardians & device     | `(tabs)/family,account`, `device` | Style                | Merge into one Account screen                                                                   |
| 9 Add guardian           | `family/add`                      | Style, Data          | Check relations and access types against the contract                                           |
| 10 New phone detected    | `(auth)/device-conflict`          | Style                | none                                                                                            |
| 11 Classroom, homework   | none                              | Feature (Homework)   | Everything                                                                                      |
| 12 Classroom, attendance | none                              | Feature (Attendance) | Everything                                                                                      |

### Teacher and bus (phone)

| Mockup screen        | Today | Gap                              |
| -------------------- | ----- | -------------------------------- |
| T1 Teacher home      | none  | Feature, Decision 4              |
| T2 Change class time | none  | Feature (Schedule), Decision 4   |
| T3 Attendance        | none  | Feature (Attendance), Decision 4 |
| T4/T5 Homework       | none  | Feature (Homework), Decision 4   |
| Bus attendant        | none  | Feature (Transport), Decision 4  |

### School portal (`apps/web-school/src/app/t/[tenantId]`)

| Mockup screen          | Today              | Gap                          | Missing                                                                      |
| ---------------------- | ------------------ | ---------------------------- | ---------------------------------------------------------------------------- |
| Header and navigation  | `layout`           | Style                        | Side menu kept, in groups; folds to icons. Campus switcher: Feature (Campus) |
| Dashboard & live queue | `queue`            | Style, Feature               | Lanes become a table. Absent, buses, schedule and bus alerts need features   |
| Attendance             | none               | Feature                      | Everything                                                                   |
| Dismissal schedule     | part of `settings` | Feature                      | Exit time per grade, changes for one day, holidays, notifying parents        |
| Transport              | none               | Feature                      | Everything                                                                   |
| Students               | `students`         | Style, Data                  | Side editor. Way home, announcement names, campus: no API                    |
| Guardians              | `guardians`        | Style                        | Side panel with history                                                      |
| Settings               | `settings`         | Style, Data                  | Audio, languages, way-home cut-off, notification switches                    |
| Displays & pairing     | `displays`         | Style, Data, Decision 6      | Gate, voice check, test announcement                                         |
| Homework (web)         | none               | Feature                      | Everything                                                                   |
| Sections               | none               | Feature (Campus), Decision 1 | Everything                                                                   |
| Staff & bus attendants | `staff`            | Style, Data, Decision 4      | Mobile number, several roles, campus, bus                                    |

### TV and owner panel

| Mockup screen | Today                                | Gap                  | Missing                                                               |
| ------------- | ------------------------------------ | -------------------- | --------------------------------------------------------------------- |
| TV display    | `web-display`                        | Style, Data, Feature | "Now calling" panel, guardian relation, schedule strip, audio, Arabic |
| Owner panel   | `web-platform` tenants, plans, audit | Style, Decision 2    | Module switches for the new features                                  |

Screens we have that the mockup does not: **kept and restyled**. Parent app: history, invitations, terms, no
account found. School: setup checklist, overview, reports, audit log, subscription, import, sign-in. Platform:
feature flags, support, users, device transfers, entitlements.

## Decisions for the business

Defaults are used until answered.

1. **Name of the boys'/girls' "section".** The code already uses `section` for the class letter ("1A").
   Default: call it `campus` in code and API; the screens still say "Section".
2. **Plan price.** The mockup charges schools per student per month (SAR 9 / ₹40). The code sells guardian
   seats through the app stores. Default: no change to billing; show no per-student price.
3. **Dark mode.** The mockup is light only (except the TV). Default: light for the school and parent apps.
   The owner panel also becomes light with its dark header.
4. **Teacher and bus attendant sign-in.** The mockup proposes mobile number and one-time code; staff use email,
   password and two-step today. The mockup itself marks this as undecided. Default: not built until answered.
5. **Consent.** The mockup asks on the code screen; the app has a terms screen. Default: keep the recorded
   terms acceptance, and have the wording checked for KSA and India.
6. **Display code.** Mockup: 6 digits; today: 8 characters. Default: keep 8 (harder to guess).
7. **Tab bar.** The mockup shows "Classroom" on some screens and "History" on others. Default: History until
   the Classroom feature exists.
8. **Optional "sent out" step.** In the mockup every request has it; today each school chooses (ADR-0008).
   Default: keep the choice.

## Steps

0. **Bug first (parent app, real mode)**: fixed. Expo's `fetch` returns a response that is not an instance of the
   global `Response`; openapi-fetch rejects such an object when a middleware returns it, so every real request
   failed. The API client's middleware no longer returns it (test: `native-response-test.ts`).
   Also fixed: the purchase-only session of a device conflict (contract 1.7.0, `GET /v1/me/invitation-options`).
1. **Redesign** (no API change), in this order:
   1. Foundation: colours, type, corner radius, self-hosted fonts, shared components.
   2. School portal: header, live queue, students, guardians, displays, settings, staff, then the kept screens.
   3. Parent app: login, home, pickup status, several children, inbox, account, add guardian, new phone.
   4. TV display. 5. Owner panel.
      Demo data that mirrors the mockup is added to the mocks for side-by-side checks.
2. **Languages**: Arabic right-to-left, then Tamil, in every app. Needs native review of the text.
3. **Campus, gates and routing**: queue, TV, staff and alerts per campus.
4. **Dismissal schedule**: exit times, one-day changes, holidays, notifications.
5. **Attendance and absence reports**, with the teacher view (decision 4).
6. **Way home and transport**: bus lists, boarding, missing-child alert, bus attendant.
7. **Homework and Classroom.**
8. **TV audio announcements.**

Steps 3 to 8 each start with the OpenAPI change, the database migration with row-level security, and an
entitlement so the module can be switched per school (as in the owner panel).

## Rules for the redesign

- Values come from the mockup's CSS, through `packages/design-tokens`.
- Text meets WCAG AA. Text on amber is dark, never white.
- Fonts are self-hosted: no call to Google Fonts (visitor data stays in the country, builds work offline).
- Use start/end instead of left/right so Arabic needs no second rewrite.
- Keep test IDs and accessibility labels.
