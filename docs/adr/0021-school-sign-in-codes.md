# ADR-0021: Guardian sign-in with school codes instead of SMS

- **Status**: Proposed
- **Date**: 2026-12-03
- **Deciders**: product owner, architecture

## Context

The team does not want the STC and Jio SMS providers. Guardian sign-in, invitation redemption and device transfer
depend on an SMS code. Many guardians are older, so the replacement must need little typing.

## Options

1. **School code (QR, number, link, letter)**: no provider, easy at a desk; the phone number is not proven, the
   school has more work.
2. Email code: needs an email address for every guardian and a mail provider per country; hard for older people.
3. WhatsApp code or another SMS company: still a provider.
4. National ID (Nafath, DigiLocker): strong, heavy integration, different per country.

## Decision

Option 1, as described in [the plan](../architecture/14-school-codes-plan.md):

1. The school issues single-use, expiring codes; only keyed hashes are stored.
2. A code activates only the profile it was issued for. It cannot open an account that has a profile in another
   school; an invitation cannot open any existing account. Such codes are added from inside a signed-in account.
3. Additional guardians wait for the primary guardian's (or school's) approval before they get a session.
4. A code for a new phone follows the existing device rule, cooldown and override. A move can also be started on the
   old phone with a QR.
5. The method is a deployment setting. OTP endpoints are refused while school codes are used; the SMS code stays.

When accepted this changes: ADR-0005 (OTP to the invited number), ADR-0006 (OTP for a number change), ADR-0007
(OTP activation across all schools, welcome SMS) and ADR-0009 (OTP after an override).

## Consequences

- No SMS provider, DLT registration or SMS cost.
- The phone number is asserted by the school, not proven. A school admin could sign in as a guardian of that school;
  audit and alerts make it visible, they do not prevent it.
- Schools handle lost phones and sign-outs.
- Contract 1.8.0 (additive): new endpoints, one permission, invitation state `awaiting_approval`, five error codes.
