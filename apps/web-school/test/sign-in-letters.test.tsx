/** Sign-in letters print in the language chosen for the guardians, not the screen's (plan 15, step 4.2). */
import { describe, expect, it, vi } from 'vitest';
import { render, waitFor } from '@testing-library/react';
import { getLanguage, t } from '@homebell/copy';
import { PrintLetters, type Letter } from '@/components/sign-in-letters';

vi.mock('qrcode', () => ({
  default: { toDataURL: () => Promise.resolve('data:image/png;base64,') },
}));

const letter = {
  guardianId: 'g1',
  fullName: 'Dana Haddad',
  created: {
    url: 'https://example.test/code',
    code: 'ABCD2345',
    signInCode: { expiresAt: '2026-12-08T10:00:00Z' },
  },
} as unknown as Letter;

describe('PrintLetters', () => {
  it('prints Arabic letters right to left while the screen stays English', async () => {
    window.print = vi.fn();
    render(
      <PrintLetters
        letters={[letter]}
        schoolName="Greenfield School"
        request={0}
        onPrinted={() => undefined}
        lang="ar"
      />,
    );
    const article = await waitFor(() => {
      const a = document.querySelector('article');
      expect(a).not.toBeNull();
      return a!;
    });
    expect(getLanguage()).toBe('en');
    expect(article.getAttribute('lang')).toBe('ar');
    expect(article.getAttribute('dir')).toBe('rtl');
    expect(article.textContent).toContain(t('school.letter.title', undefined, 'ar'));
    expect(article.textContent).not.toContain(t('school.letter.title', undefined, 'en'));
    // The guardian's name keeps its own direction inside the Arabic sentence.
    expect(article.textContent).toContain('⁨Dana Haddad⁩');
  });
});
