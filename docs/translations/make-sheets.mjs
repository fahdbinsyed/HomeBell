// Makes the translation review sheets from the catalogs: node docs/translations/make-sheets.mjs (Node 23+).
import { writeFileSync } from 'node:fs';
const base = new URL('../../packages/copy/src/i18n/catalogs/', import.meta.url).href;
const { en } = await import(base + 'en.ts');
const cats = { ar: (await import(base + 'ar.ts')).ar, ta: (await import(base + 'ta.ts')).ta };
const FORMS = ['zero', 'one', 'two', 'few', 'many', 'other'];
const isPlural = (n) =>
  n && typeof n === 'object' && 'other' in n && Object.keys(n).every((k) => FORMS.includes(k));
const WHERE = {
  common: 'All apps',
  language: 'All apps',
  time: 'Parent app',
  labels: 'All apps (names of statuses, roles…)',
  errors: 'All apps (error messages)',
  app: 'Parent app (phone)',
  display: 'TV display',
  web: 'School portal',
  school: 'School portal',
  notify: 'Notifications (phone)',
};
const FORM_NOTE = {
  ar: {
    zero: 'when the number is 0',
    one: 'when the number is 1',
    two: 'when the number is 2',
    few: 'numbers 3–10',
    many: 'numbers 11–99',
    other: 'numbers 100+ (and others)',
  },
  ta: { one: 'when the number is 1', other: 'any other number' },
};
const get = (o, path) => path.reduce((n, k) => n?.[k], o);
function* rows(node, path = []) {
  for (const [k, v] of Object.entries(node)) {
    const p = [...path, k];
    if (typeof v === 'string' || isPlural(v)) yield [p, v];
    else yield* rows(v, p);
  }
}
const csv = (s) => `"${String(s ?? '').replace(/"/g, '""')}"`;
const ph = (s) => [...new Set(String(s).match(/\{\w+\}/g) ?? [])].join(' ');
for (const [lang, cat] of Object.entries(cats)) {
  const head = [
    'Where',
    'Key',
    'Plural form',
    'English',
    lang === 'ar' ? 'Arabic draft' : 'Tamil draft',
    'Keep these exactly',
    'OK? (Y/N)',
    'Your correction',
    'Comment',
  ];
  const out = [head.map(csv).join(',')];
  let n = 0;
  for (const [p, v] of rows(en)) {
    const d = get(cat, p);
    if (typeof v === 'string') {
      out.push([WHERE[p[0]], p.join('.'), '', v, d, ph(v), '', '', ''].map(csv).join(','));
      n++;
    } else {
      for (const f of FORMS) {
        if (d?.[f] === undefined) continue;
        const e = v[f] ?? v.other;
        out.push(
          [
            WHERE[p[0]],
            p.join('.'),
            `${f}: ${FORM_NOTE[lang][f] ?? ''}`,
            e,
            d[f],
            ph(e),
            '',
            '',
            '',
          ]
            .map(csv)
            .join(','),
        );
        n++;
      }
    }
  }
  const file = new URL(`review-${lang}.csv`, import.meta.url);
  writeFileSync(file, '\uFEFF' + out.join('\r\n') + '\r\n', 'utf8');
  console.log(lang, n, 'rows');
}
