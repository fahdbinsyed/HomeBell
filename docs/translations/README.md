# Translation review (plan 15, decision 5)

The Arabic and Tamil text in HomeBell is a draft. It is not shown to real users until a native speaker has checked
it. These sheets hold every line, with the English next to it.

- `review-ar.csv`: Arabic for Saudi Arabia (about 1,480 lines). Dates are Gregorian and numbers use 0–9.
- `review-ta.csv`: Tamil for India (about 1,400 lines).

Open the file in Excel or Google Sheets (it is UTF-8).

## How to review

For each line:

1. Read the English, then the draft.
2. In **OK? (Y/N)**, write Y if the draft is right, or N if it is not.
3. If N, write the better text in **Your correction**.
4. Use **Comment** for questions.

Please keep these as they are:

- Words in curly brackets, such as `{name}`, `{count}` or `{date}`. The app puts a value there. You may move them
  within the sentence.
- Brand and store names: HomeBell, neuXplus, App Store, Google Play, iPhone, Android.

## What the columns mean

- **Where**: the place the text appears: the parents' phone app, the school portal (website for staff), the TV
  display at the gate, notifications, or all of them.
- **Plural form**: some lines change with a number. Arabic has six forms (0, 1, 2, 3–10, 11–99, 100 and others);
  Tamil has two (1, and any other number). Each form is its own line.
- **Keep these exactly**: the curly-bracket words in the English line.

The language should be clear and short, for parents and school staff, not formal or technical. Notes on tone or
words used many times (for example the words for "guardian", "pickup" or "sign-in code") are very welcome.

## After the review

A developer copies the corrections into `packages/copy/src/i18n/catalogs/ar.ts` and `ta.ts`. Then the drafts can be
turned on in real builds. The sheets are made again from the catalogs (`docs/translations/make-sheets.mjs`), so make
a fresh copy before each review round.
