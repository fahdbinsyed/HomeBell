# School sign-in codes plan (no SMS)

Status: proposed. Steps 1 to 4 (contract, mock, server, school portal) are done; the parent app is not
built. Decision record: [ADR-0021](../adr/0021-school-sign-in-codes.md).

Guardians sign in with a one-time code issued by their school instead of an SMS code. Staff sign-in (email,
password, two-step) does not change. The first choice, made for older people, is a QR code at the school desk.

## How a guardian signs in

| Situation                    | What happens                                                                                              |
| ---------------------------- | --------------------------------------------------------------------------------------------------------- |
| First time, at school        | Staff check identity, open the guardian in the portal, show a QR. Guardian scans it and taps Confirm      |
| Camera does not work         | Guardian types the mobile number and an 8-digit code shown by staff                                       |
| First time, from home        | School shares a link or prints a letter. Guardian opens it (or types 10 characters), enters mobile number |
| New or lost phone            | New code from the school, or a move QR shown on the old phone                                             |
| Signed out or idle too long  | Same phone: new code, no device transfer. The app warns before sign-out                                   |
| Additional guardian          | Invitation code or QR from the primary guardian, who then approves the new phone                          |
| Approver's own phone is lost | The school signs the primary guardian in first; a school admin can also approve                           |

Sessions also end after 365 days however much they are used, so without a change every guardian would need a new
code each year, many at the same time (decision 7).

The app must be installed before scanning. A QR opened without the app shows a page that explains how to install
it, then asks for a second scan.

## Code types

|                     | Desk QR                      | Desk number (backup)    | Link or letter                       |
| ------------------- | ---------------------------- | ----------------------- | ------------------------------------ |
| Secret              | 128-bit random               | 8 digits                | 10 random characters, as invitations |
| Life                | 15 minutes                   | 15 minutes              | 72 hours                             |
| Mobile number typed | No, staff checked the person | Yes                     | Yes                                  |
| Found by            | Keyed hash                   | Number, then keyed hash | Keyed hash                           |
| Wrong tries         | Rate limit per IP and device | 5, then code is dead    | 5 wrong numbers, then code is dead   |

The desk QR and desk number are one issued code with two ways in; using one ends both.

Rules for all of them:

- Single use, consumed in the same transaction that creates the session; the phone that uses it becomes the
  account's device. Two phones racing: one wins.
- A new code cancels the guardian's older open codes. Staff can revoke one. Blocking or deactivating the guardian
  or changing the number also cancels them.
- Only keyed hashes are stored. A code is shown once and is never logged or put in the audit log.
- Opening a link or QR never uses the code. The app shows the school name, then asks for Confirm (a POST).
  It shows no child's name before sign-in.
- The link keeps the secret after `#`, so it does not reach a web server's logs. It uses the verified `https`
  app link only, never `homebell://`, which another app can claim.
- Unknown number, wrong code and expired code give the same answer.
- Successful use: notify the previous phone, show "used on <model> at <time>" in the portal. If the wrong person
  used it, staff block the guardian.
- Lockout, per-IP and per-device limits are separate from the SMS limits but follow the same pattern.

## The main risk: one account across several schools

One phone number is one account (ADR-0006), and signing in shows the children of **every** school. Today the SMS
proves the number. With codes, two things would become possible if nothing else changed:

1. School B registers a parent of School A, issues itself a code, and sees School A's children.
2. A primary guardian invites a stranger's number, keeps the code, redeems it, and becomes that stranger
   (`RedeemInvitationAsync` signs in as the owner of the number).

Sessions and `MeBuilder` read all of a user's profiles; they cannot be limited to one school today. The rule
therefore is:

- A code activates only the profile it was issued for. `ActivatePendingAsync`, which activates every school,
  is not used in this flow. This includes the device transfer path.
- **A code opens an account only when that account has no profile in another school** and, for an invitation, no
  other profile at all. Pending and blocked profiles count.
- A code added from inside an account must belong to that account (same user and number). A forwarded code cannot
  attach another person's profile.
- Otherwise the code can only be **added from inside the account**: the guardian, already signed in on their own
  phone, scans it and the new school or child appears.
- If that guardian has also lost the phone: platform support after checking with
  each school involved. The refusal says "contact support" and does not name or confirm another school.
- A staff account also counts as an existing account for an invitation. The refusal tells the holder of an invitation
  that the number has an account; seats and their 5 reassignments limit the tries, so this is accepted.
- The rule is checked when the code is used, inside the transaction, not only when it is issued. A claim is checked
  at claim, approval and completion.
- **Pending profiles of other schools are hidden** from `Me`, `/v1/me/children` (children and school contexts) and every
  other guardian read until that school's own code is added. Today the server shows pending primary profiles, so a
  school that adds a number later would be revealed. Step 3 hides them under school codes, and a school that adds a
  number already active elsewhere no longer gets an active profile by itself.

The pilots have one school each in separate deployments, so this will be rare, but it must be in the first
version. Limiting a session to chosen schools is the later, better answer, with its own decision.

Remaining risk: a dishonest admin can still issue a code and sign in as a guardian **of their own school**. The
old phone is alerted and the audit names the admin, but a guardian who never signed in has no old phone to alert.
A required second staff approval would reduce this; it is not in the first version.

## Where SMS is used today, and what replaces it

| Today                                          | Replacement                                                                            |
| ---------------------------------------------- | -------------------------------------------------------------------------------------- |
| First activation and login                     | School code                                                                            |
| Invitation redemption                          | Invitation code + number, then approval by the primary guardian                        |
| Device transfer (login OTP, then conflict)     | School code or move QR, then the existing conflict screen                              |
| Cooldown override (ADR-0009), then login OTP   | Code plus the existing override: reason, 2 per term, transfer marked suspicious        |
| Suspicious login and recovery                  | School code (platform support for multi-school accounts)                               |
| Phone number change (ADR-0006, OTP new number) | School staff change it in person for one-school accounts; support when several schools |
| Welcome SMS                                    | Printable welcome letter, one guardian or a class                                      |
| `GET /me/profile` bug in limited session       | Fix first: this is the same device-conflict path                                       |

The SMS pipeline (`IOtpSender`, `Sms.cs`) stays in the code. Sign-in method is a deployment setting,
`GuardianSignIn:Method` = `school_code` or `otp`. With `school_code`, every OTP endpoint is refused, so it cannot
be used to get around the rules above.

Consequence to accept: a phone number is no longer proven, only asserted by the school.

## Approval of an additional guardian

Invitation: `pending` → code and number accepted → `awaiting_approval` → approved (`redeemed`, guardian active) or
refused (`revoked`).
Until approved the new phone has no session, only a short-lived token bound to that install that can ask "approved
yet?". It expires with the invitation. The approver sees name and phone model, and gets a push and an inbox item.
An additional guardian who loses their phone gets a school code, like anyone else.

## Permissions

New permission `school.guardians.sign_in_codes`: issue, revoke, print, approve. Default: school admin only.
Front desk does not have `guardians.read` today; giving the desk this job needs a limited search screen (name and
class only) and is a later choice. Platform staff cannot issue codes for guardians without the support process.

## Build order

1. **Limited-session bug** (existing, same area): done, contract 1.7.0.
2. **Contract** (1.8.0, OpenAPI, enums, error codes, permission) and mock handlers (scenario `school_codes`): done.
   The API is the contract; three points differ from the first draft of this plan:
   - waiting for approval is a state of the **invitation** (`awaiting_approval`), the guardian stays pending;
   - a move starts on the **old phone** (`POST /v1/me/device-move-codes` shows a QR), so nobody can send approval
     requests to a guardian;
   - issuing does not create the cooldown override itself; it returns `cooldownEndsAt` and the portal then uses the
     existing override (reason, 2 per term).
3. **Database and server**: `guardian_sign_in_code` in the Guardians module, tenant-owned with row-level security,
   reached by Identity through an interface (as `IGuardianInvitations`); clean-up worker; audit; cross-school rule:
   done. `GuardianSignIn:Method` (`school_code` default since 2026-12-11, `otp`) chooses the method per deployment. Choices made here:
   - wrong tries are counted before comparing, outside the transaction, so an error answer cannot undo them;
   - a wrong number counts against every open desk code of that phone number;
   - the conflict token of a school code remembers its school and is checked again at the transfer;
   - a changed number puts a primary guardian back to pending and cancels open codes; an additional guardian's number
     cannot be changed (revoke and invite again);
   - the claim token ends with the invitation, approved or not;
   - sessions: 120 idle days; each refresh on the registered phone moves the yearly limit.
     Accepted limit: an additional guardian who once used the app and lost both phone and access cannot claim a new
     invitation (`INVITATION_ACCOUNT_EXISTS`); a school code from the school that approved them, or support.
4. **School portal**: "Sign-in code" on the guardian page (QR, number, link, letter), open codes, revoke, printing
   a class: done. Shown only when the deployment uses `school_code` and the person has the permission; the SMS texts
   and "Send welcome SMS" are hidden then. Choices made here:
   - the QR is drawn in the browser; the secret stays in the open dialog (letters: the open page) and is never shown again;
   - making a new code asks first when one is still open; the dialog says when the code was used;
   - letters go to the primary guardians of one class, by default only those not activated; no child's name on paper;
   - a waiting phone is approved or refused on the guardian's page. There is no list of all waiting phones: the API has
     none, and the primary guardian is the normal approver;
   - letters and screens are English until the Languages step.
5. **Parent app** (built, December 2026; tested with mocks, not on a phone): first screen (I have a code / I have an
   invitation), large text, one button per screen, confirm, waiting for approval, approve a phone, move QR, add a code
   or invitation from inside the account, warning before sign-out. Choices made here:
   - no scanner inside the app yet: ADR-0017 allows no camera. The phone's own camera opens the link; typing is the
     other way. A scanner is still recommended because older phones vary, and needs an ADR-0017 amendment, a camera
     library and a new build;
   - the link's secret is taken out before the router sees it (`+native-intent.tsx`) and stays in memory; only the
     verified `https` link is accepted, never `homebell://`;
   - the claim token is in secure storage, so waiting survives closing the app;
   - the move QR has no typed form: it works only once `homebell.app` serves the app-link files.
6. **Docs, tests, pilot** (December 2026). The server tests above exist in `SchoolCodeTests` (plus row-level
   security in `TenantIsolationTests` and the 2-per-term limit in `DeviceTransferTests`); the app has jest tests and a
   Maestro flows for the mock build (`e2e/school-code.yaml`, `e2e/invitation-school-code.yaml`; not yet run). The pilot steps, the school office guide and the
   test with older parents are in [the pilot guide](../runbooks/pilot-school-codes.md). The pilot itself has not
   started: it needs the new app build, the `homebell.app` link files and real-phone runs first.

Deferred: a platform operation for support to help a guardian who uses several schools and lost the phone. Until then
the schools sort it out by hand; each pilot deployment has one school.

Arabic and Tamil text depends on the Languages step of plan 13.

## Must be checked before building

- `homebell.app` is ours and serves the Android and iOS app-link files. Links and the phone camera depend on it.
  The Android link filter now covers `/invite` and `/sign-in` (needs a new native build).
- The app keeps `#` content when it opens a link, on Android and iOS.
- App Store and Play review need a test login: a demo school with a code that works for reviewers.
- Legal: consent wording (KSA, India), and whether the school may hand over codes this way.

## Tests that must exist

Expired, used, revoked, replaced and wrong code; two phones at once; link opened without confirming; 5 wrong tries;
the same answer for unknown numbers; School B cannot open a School A account; an invitation cannot open an existing
account; profile added at another school after the code was issued;
a forwarded code cannot be added to another person's account; cooldown and the limit of 2; no session before
approval; OTP endpoints refused; row-level security; codes absent from logs and audit. Plus: 5 to 10 older users at
each pilot school.

## Decisions for the business

| #   | Question                                                                               | Default used until answered                  |
| --- | -------------------------------------------------------------------------------------- | -------------------------------------------- |
| 1   | Who issues codes?                                                                      | School admins only                           |
| 2   | Expiry: desk / link                                                                    | 15 minutes / 72 hours                        |
| 3   | Must the primary guardian approve additional phones?                                   | Yes                                          |
| 4   | Days unused before signing in again (60 today)                                         | 120, so a summer holiday fits                |
| 5   | Second staff approval for each code?                                                   | No                                           |
| 6   | May a move QR from the old phone skip the 30-day wait?                                 | No                                           |
| 7   | Sign-in ends after 365 days today. Renew it while the same registered phone is in use? | Yes; otherwise a code round each school year |
