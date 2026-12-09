'use client';
import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import QRCode from 'qrcode';
import type { SignInCodeCreated } from '@homebell/contracts';
import { formatDateTime, getLanguage, languageOf, t, type LanguageCode } from '@homebell/copy';
import { spellCode } from '@/lib/sign-in-codes';

/** Made in the browser: the secret in the URL is never sent to an image service. */
export const qrImage = (url: string): Promise<string> =>
  QRCode.toDataURL(url, {
    margin: 2,
    width: 480,
    color: { dark: '#0E121A', light: '#FFFFFF' },
  });

export interface Letter {
  guardianId: string;
  fullName: string;
  created: SignInCodeCreated;
}

/**
 * Letters, one per page, hidden on screen. No child's name. Stays mounted while the letters exist: on tablets the
 * print window opens after `print()` has returned. Prints each time `request` grows.
 */
export function PrintLetters({
  letters,
  schoolName,
  request,
  onPrinted,
  lang = getLanguage(),
}: {
  letters: Letter[];
  schoolName: string;
  request: number;
  onPrinted: () => void;
  /** The guardians' language, which may differ from the screen's (decision 2). */
  lang?: LanguageCode;
}) {
  const [images, setImages] = useState<string[] | null>(null);
  const sheet = useRef<HTMLDivElement>(null);
  const printed = useRef(onPrinted);
  printed.current = onPrinted;
  useEffect(() => {
    let cancelled = false;
    setImages(null);
    // Without a QR the letter still has the typed code.
    Promise.all(letters.map((l) => qrImage(l.created.url).catch(() => ''))).then(
      (x) => !cancelled && setImages(x),
    );
    return () => {
      cancelled = true;
    };
  }, [letters]);
  useEffect(() => {
    if (!images || !request) return;
    let cancelled = false;
    const pics = [...(sheet.current?.querySelectorAll('img') ?? [])];
    void Promise.all(pics.map((i) => i.decode().catch(() => undefined))).then(() => {
      if (cancelled) return;
      window.print();
      printed.current();
    });
    return () => {
      cancelled = true;
    };
  }, [images, request]);
  if (images?.length !== letters.length) return null;
  return createPortal(
    <div ref={sheet} className="hb-print bg-white text-black">
      {letters.map((l, i) => (
        <article
          key={l.guardianId}
          lang={languageOf(lang).code}
          dir={languageOf(lang).dir}
          className="hb-letter flex flex-col gap-5 p-6 text-[15pt]"
        >
          <header>
            <p className="text-[12pt]">{schoolName}</p>
            <h1 className="text-[22pt] font-extrabold">
              {t('school.letter.title', undefined, lang)}
            </h1>
            <p className="text-[12pt]">{t('school.letter.for', { name: l.fullName }, lang)}</p>
          </header>
          <ol className="flex list-decimal flex-col gap-2 ps-7">
            <li>{t('school.letter.step1', undefined, lang)}</li>
            <li>{t('school.letter.step2', undefined, lang)}</li>
            <li>
              {t('school.letter.step3', { button: t('common.confirm', undefined, lang) }, lang)}
            </li>
          </ol>
          {images[i] && <img src={images[i]} alt="" width={260} height={260} />}
          <p>
            {t('school.letter.code', undefined, lang)}{' '}
            <strong className="font-mono text-[24pt]" dir="ltr">
              {spellCode(l.created.code ?? '')}
            </strong>
          </p>
          <p>
            {t(
              'school.letter.worksUntil',
              { date: formatDateTime(l.created.signInCode.expiresAt, lang) },
              lang,
            )}
          </p>
          <p>{t('school.letter.private', undefined, lang)}</p>
        </article>
      ))}
    </div>,
    document.body,
  );
}
