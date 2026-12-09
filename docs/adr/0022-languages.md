# ADR-0022: Languages in every app, chosen per school and per person

- **Status**: Proposed
- **Date**: 2026-12-04
- **Deciders**: product owner, architecture

## Context

The pilots are in Saudi Arabia (Arabic, right to left) and India (Tamil). More languages will follow, and each
school needs different ones. Today all screen text is English and written into the code. Many guardians are older
and must be able to change the language before signing in.

## Options

1. **Text files shipped with the apps**: simple, works offline, reviewed in the normal release; a new language
   needs a release (the phone app through the stores).
2. **Text downloaded from the server**: new languages without a release; needs versioning, caching, review before
   publishing and an editor in the owner panel.
3. A third-party translation service at run time: text and data leave the country; no.

## Decision

Option 1, with the text kept as data files so option 2 can be added later. English is the source and fallback. A
school turns on languages from the shipped list and sets a default; each person picks one, saved on their profile.
Before sign-in, every shipped language is offered. The server writes push and notification text in the
recipient's language from the same files. Translations are reviewed by a native speaker before real users see
them. Details: [plan 15](../architecture/15-languages-plan.md).

## Consequences

- Adding a language is a release, about a week for the phone app through store review.
- Every new screen must use the text files; a test fails when a language misses a key.
- Right-to-left support and Arabic and Tamil fonts need a new native build of the parent app.
