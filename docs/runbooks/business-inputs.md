# What only the business can provide (before the pilots)

One page, in the order that unblocks the most. The developer work that goes with each item is in
[launch-checklist.md](launch-checklist.md). Status: 5 December 2026.

## Step 1: first, because nothing can be tried with real people without it

1. **Hosting in each country.** A provider and data centre in Saudi Arabia and in India (data must stay in the
   country). In each: a PostgreSQL 17 database, a Redis 7 cache, a load balancer, and someone who can give a
   developer access.
2. **Domain names and certificates.** The web addresses for the school portal, the TV display and the API in each
   country, plus `homebell.app` for the phone app's links. TLS certificates for all of them.
3. **An email service (SMTP relay)** for staff emails: invitations and password resets.
4. **Apple Developer account** (as an organisation, which needs a D-U-N-S number and can take a few weeks) and a
   **Google Play Console account**.
5. **Test phones**: at least one Android and one iPhone in each country, on local SIM cards.

## Step 2: decisions

6. **One app or two?** Either one listing per country in the stores, or one app that picks the country from the
   phone number (+966 or +91). The second is less work for parents and needs a small change in the app.
7. **Seat price** for an extra family member, per country (SAR and INR). The pilot can start with seats the
   school grants for free.
8. **Per-school SMS limit**: only matters if SMS sign-in comes back. With school codes, skip for now.

## Step 3: people

9. **Two pilot schools**, one per country. From each: a contact person, the class list (CSV), and 5 to 10 older
   parents willing to try the app first.
10. **Translation reviewers**: a native Arabic (Saudi) speaker and a native Tamil speaker. They use
    [the review sheets](../translations/README.md) (about 1,400 lines each). Until they finish, the app shows English
    only.
11. **Privacy policy and terms of use** for each country, checked by someone who knows local law (Saudi PDPL,
    India DPDP Act).

## Step 4: for paid seats and notifications (the pilot can start without these)

12. **Firebase project** (free) and the **Apple push key** from the Apple account, so parents get notifications
    when the app is closed.
13. **In-app product** (one extra guardian seat for the current term) created in both stores, a Google Cloud
    service account for Play, and test buyers.

## Not needed any more

- STC and Jio SMS contracts: replaced by school sign-in codes (ADR-0021).

## Rough order

Items 1–5 together (the Apple account is the slowest) → 6 → staging is set up and real phones are tested → 9 and 10
in parallel → pilot → 12, 13 and 7 when paid seats start.
