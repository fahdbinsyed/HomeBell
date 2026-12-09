# Pilot: guardian sign-in with school codes

For the two pilot schools (one in Saudi Arabia, one in India). How guardians sign in without SMS:
[plan 14](../architecture/14-school-codes-plan.md), [ADR-0021](../adr/0021-school-sign-in-codes.md) (still
Proposed). This guide is what we hand to the pilot team and the school office.

## 1. Before the pilot

All of these must be done first. Each one blocks the pilot.

- **Server**: `GuardianSignIn__Method=school_code` in the region (`ksa` or `india`). One school per deployment.
  SMS sign-in is turned off, and nothing else is needed for it.
- **App build**: a new native build of the guardian app (EAS). It adds the `/sign-in` link. Expo Go cannot open
  `https://homebell.app` links.
- **homebell.app**: serves `assetlinks.json` (Android) and `apple-app-site-association` (iOS) for `/invite` and
  `/sign-in`, and a page at `/sign-in` saying how to install the app. Parents who scan a code without the app land
  on that page. For UAT the staging server does this on its own link host for the HomeBell UAT app
  ([uat-app.md](uat-app.md)); `homebell.app` is still needed for the real app.
- **Real phones** (one Android and one iPhone per country, on local carriers). Each of these passes:
  - scanning the desk QR with the phone's own camera opens the app at the school's name;
  - the letter link opens the app the same way. This also proves the phone keeps the `#…` part of the link;
  - the typed 8-digit number with the mobile number;
  - the typed 10-character letter code;
  - an invitation, approved by the primary guardian;
  - moving to a new phone with the move QR.

  These runs are by hand, with codes the school portal makes on staging. The Maestro flows `school-code.yaml` and
  `invitation-school-code.yaml` (in `apps/mobile-guardian/e2e/`) use mock data, so they run only on the mock build;
  they switch to the school-code scenario themselves. Approving the invited phone needs a second phone and is done by
  hand.

- **Seats**: an extra family member needs a seat. The pilot school grants seats first, or invitations cannot be
  made.
- **Store review**: reviewers need a working code. A letter code lasts 72 hours, and review can take longer. Either
  the team makes a fresh code for each submission (in a demo school) and puts it in the review notes, or the
  business picks another way. Do not build a code that never expires.
- **Business and legal**: the 7 open questions in plan 14 (the defaults apply until answered), and the consent
  wording for KSA and India. Legal also confirms that the school may hand out codes this way.

## 2. For the school office

**Who**: only school admins make codes. Every code is in the audit log and on the guardian's page.

**First check who the person is.** Whoever uses a code signs in as that guardian.

| The parent is…                               | Do this on the guardian's page                                                                                                                                                                       |
| -------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| At the desk                                  | **Show sign-in code**. The parent points the phone's camera at the QR, or types the 8-digit number in the app with their mobile number. It works for 15 minutes.                                     |
| Not at school                                | **Link or letter**. Send the link, or print it. It works for 72 hours.                                                                                                                               |
| A whole class needs letters                  | **Guardians → Print sign-in letters**: one page per primary guardian, no child's name. Codes cannot be shown again after leaving the page.                                                           |
| An extra family member (grandparent, driver) | The primary guardian invites them in the app. When they accept, their phone waits. The primary guardian approves it in the app. If needed, the school approves or refuses it on the guardian's page. |

- A new code stops the old one. **Stop code** stops it at once.
- If the wrong person used a code: **block** the guardian at once, which ends that phone's access. A blocked guardian
  cannot get a code. When the right person is with you: **unblock**, make a new code, and they sign in on their own
  phone. If the account moved phones in the last 30 days, also allow an early transfer (below).
- **New phone within 30 days**: the app refuses to move. If the phone was lost or stolen, allow an early transfer
  on the guardian's page (at most 2 per guardian per term), then give a new code.
- **"Contact HomeBell support"** in the app means the account is also used by another school. The parent uses
  their old phone, or the school calls support.

**Tell parents:** keep the code private. Don't photograph it, forward it, or send a picture of the letter.

## 3. Testing with older parents

Before going wider, 5 to 10 older parents at each school, ideally some who rarely use apps. The numbers in this
section (ages, minutes, pass rate) are proposals; confirm them with the business.

**Setup:** their own phone, the app not installed. One staff member watches and does not help unless the parent
is stuck for about 2 minutes (proposed). Use the language the parent prefers. Arabic and Tamil are not in the app yet, so note
where English was a problem.

**Tasks**

1. Install HomeBell and sign in with the desk QR (camera).
2. Sign out (the app warns first). Staff shows a **new** sign-in code (the first one is used up); sign in with its
   8-digit number.
3. Accept an invitation from a family member, then approve it on the primary guardian's phone.
4. Move to a second phone with the move QR. Only with the parent's own second phone, or a test account: a move
   starts the 30-day wait, and the account stays on the phone it moved to.
5. Request a pickup.

**Record for each parent and task:** minutes taken, where they stopped, what they asked, whether staff had to touch
the phone, and the phone model and Android or iOS version.

**Passes when** (proposed): at least 8 in 10 parents finish tasks 1, 2 and 5 alone, in under 5 minutes each, and nobody signs
in to the wrong account. Write every problem in the log below. A problem that blocks a parent is fixed before the
pilot grows.

| Date | School | Parent (no name) | Task | Minutes | Stuck at | Help given | Phone |
| ---- | ------ | ---------------- | ---- | ------- | -------- | ---------- | ----- |
|      |        |                  |      |         |          |            |       |

## 4. What is not in the pilot

- No QR scanner inside the app: the phone's own camera opens the link. ADR-0017 allows no camera. A scanner needs
  an amendment and a new build, and is worth adding if older phones' cameras do not open links.
- Arabic and Tamil (Languages step of plan 13).
- The TV display is unchanged.
- A support tool for a guardian who uses several schools and lost the phone (deferred). Each pilot deployment has
  one school.
