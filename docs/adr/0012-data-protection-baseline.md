# ADR-0012: Target market, data protection, retention

- **Status**: **Proposed — launch market decided (Saudi Arabia, 2026-11-25); cloud provider, consent and retention still open**
- **Date**: 2026-11-22

## Context

Student and guardian data is regulated differently per country (e.g. FERPA/COPPA and state student-privacy
laws in the US, GDPR/UK GDPR in Europe, PDPL in Saudi Arabia/UAE, local data-protection laws elsewhere).
Decided 2026-11-25: launch in **Saudi Arabia**, hosted **in the Kingdom** (region key `sa-central`). The
Saudi PDPL (SDAIA) therefore applies, and its rules on transferring personal data outside the Kingdom
apply too. New schools default to country `SA`, region `sa-central`, timezone `Asia/Riyadh`.

Decided 2026-11-26: the first implementation and testing happen in **one pilot school in Saudi Arabia
and one in India**. Each country is a separate deployment: the Saudi school in `sa-central`, the India school in India (`in-west`). No personal data moves between them. India adds a second jurisdiction: the Digital Personal Data Protection Act 2023
(DPDP) and its rules, which include verifiable parental consent for children's data. Expected SMS
providers for OTP: **STC** in Saudi Arabia, **Jio** in India. They plug in behind the existing
`IOtpSender` (`Smtp:OtpDelivery`). Each country is its own deployment, so each deployment configures
one provider (guardian identity is global and `/otp/send` carries no tenant, ADR-0006). Conditions before
real OTP traffic:

- **Saudi Arabia:** register the sender name with CST through the provider. OTP text follows the
  provider's approved template.
- **India:** TRAI DLT registration (principal entity, header/sender ID, and OTP content template,
  e.g. on Jio TrueConnect). The sent text must match the registered template exactly; unregistered
  messages are dropped.

## Proposed baseline (applies until this ADR is accepted)

- School = data controller, HomeBell/neuXplus = processor; DPA per tenant.
- No child accounts; children never use the app; minimal student fields.
- `Tenant.region` + `countryCode` captured at tenant creation; hosting region pinned per tenant placement.
- Default retention: pickups term + 1 year; audit 3 years; OTP logs 90 days; revoked sessions/devices
  90 days; notifications 90 days; import files 30 days; offboarded tenants purged 90 days after
  offboarding starts.
- Guardian terms/privacy acceptance recorded at activation (`termsVersion`).
- Data-subject export/delete tooling for school admins.

## Contract impact

None blocking: region, country, retention values and consent fields are already in the contract; legal
specifics change configuration, not shapes.

## To decide

1. ~~Launch country~~ Saudi Arabia (decided). 2. ~~Hosting region~~ in-Kingdom (decided); cloud provider
   and data-centre region still to pick. 3. Whether parental consent must be collected by
   HomeBell or is covered by the school's enrolment consent (for India, DPDP requires verifiable
   parental consent). 4. Any mandated retention periods. 5. ~~Where the India pilot school's data is
   hosted~~ in India, region key `in-west`, as a separate deployment from Saudi (decided 2026-11-26).
   Cloud provider and data centre for India are still to pick. 6. SMS contracts with STC and Jio (or an aggregator), plus the sender-ID and DLT registrations.
