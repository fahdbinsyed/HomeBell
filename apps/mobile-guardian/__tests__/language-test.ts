import { directionStep } from '@/features/language';

describe('layout direction', () => {
  it('does nothing when the direction already matches', () => {
    expect(directionStep(true, true, false)).toBe('ok');
    expect(directionStep(false, false, true)).toBe('ok');
  });

  it('restarts once to change direction', () => {
    expect(directionStep(true, false, false)).toBe('reload');
    expect(directionStep(false, true, false)).toBe('reload');
  });

  it('never restarts twice in a row (Expo Go resets the direction)', () => {
    expect(directionStep(true, false, true)).toBe('give-up');
    expect(directionStep(false, true, true)).toBe('give-up');
  });
});

const mockStore = new Map<string, string>();
const mockReload = jest.fn(() => Promise.resolve());
jest.mock('expo', () => ({ reloadAppAsync: () => mockReload() }));
let mockLocales: { languageTag: string }[] = [];
jest.mock('expo-localization', () => ({ getLocales: () => mockLocales }));
jest.mock('@/platform/secure-store', () => ({
  secureStore: {
    get: (k: string) => Promise.resolve(mockStore.get(k) ?? null),
    set: (k: string, v: string) => Promise.resolve(void mockStore.set(k, v)),
    delete: (k: string) => Promise.resolve(void mockStore.delete(k)),
  },
}));

describe('applyDirection', () => {
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { I18nManager } = require('react-native') as typeof import('react-native');
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { applyDirection } = require('@/features/language') as typeof import('@/features/language');

  beforeEach(() => {
    mockStore.clear();
    mockReload.mockClear();
    Object.defineProperty(I18nManager, 'isRTL', { value: false, configurable: true });
  });

  it('restarts once for Arabic, then stops even if the direction did not change', async () => {
    expect(await applyDirection('ar')).toBe(false);
    expect(mockReload).toHaveBeenCalledTimes(1);
    expect(mockStore.get('hb.directionReload')).toBe('1');
    // After the restart the direction is still left-to-right (Expo Go): no second restart.
    expect(await applyDirection('ar')).toBe(true);
    expect(mockReload).toHaveBeenCalledTimes(1);
    expect(mockStore.has('hb.directionReload')).toBe(false);
  });

  it('keeps English left-to-right without restarting', async () => {
    expect(await applyDirection('en')).toBe(true);
    expect(mockReload).not.toHaveBeenCalled();
  });
});

describe('startLanguage', () => {
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { getLanguage, showDraftLanguages } =
    require('@homebell/copy') as typeof import('@homebell/copy');
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { startLanguage } = require('@/features/language') as typeof import('@/features/language');

  beforeEach(() => {
    mockStore.clear();
    mockLocales = [];
  });
  afterEach(() => showDraftLanguages(false));

  it('uses English when the saved language is a draft this build does not offer', async () => {
    showDraftLanguages(false);
    mockStore.set('hb.language', 'ta');
    await startLanguage();
    expect(getLanguage()).toBe('en');
  });

  it('uses a saved draft language in mock and development builds', async () => {
    showDraftLanguages(true);
    mockStore.set('hb.language', 'ta');
    await startLanguage();
    expect(getLanguage()).toBe('ta');
  });

  it('uses the phone language when none was chosen and it is offered', async () => {
    showDraftLanguages(true);
    mockLocales = [{ languageTag: 'ar-SA' }, { languageTag: 'en-US' }];
    await startLanguage();
    expect(getLanguage()).toBe('ar');
    // A real build does not offer the draft: English.
    showDraftLanguages(false);
    await startLanguage();
    expect(getLanguage()).toBe('en');
  });
});

describe('offeredLanguages', () => {
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { showDraftLanguages } = require('@homebell/copy') as typeof import('@homebell/copy');
  // eslint-disable-next-line @typescript-eslint/no-require-imports
  const { offeredLanguages } =
    require('@/features/language') as typeof import('@/features/language');
  afterEach(() => showDraftLanguages(false));

  it('offers only English in a real build', () => {
    expect(offeredLanguages()).toEqual(['en']);
  });

  it("offers the languages of the person's schools", () => {
    showDraftLanguages(true);
    expect(offeredLanguages()).toEqual(['en', 'ar', 'ta']);
    expect(offeredLanguages([['en', 'ar'], ['en']])).toEqual(['en', 'ar']);
    // An older server sends no list: every language.
    expect(offeredLanguages([['en'], undefined])).toEqual(['en', 'ar', 'ta']);
  });
});
