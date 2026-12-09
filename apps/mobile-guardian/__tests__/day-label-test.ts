import { dayLabel, greeting } from '@/features/day-label';

it('labels today and yesterday by calendar day, not by 24 hours', () => {
  const now = new Date(2026, 11, 3, 0, 30);
  expect(dayLabel(new Date(2026, 11, 3, 0, 5).toISOString(), now)).toBe('Today');
  expect(dayLabel(new Date(2026, 11, 2, 23, 50).toISOString(), now)).toBe('Yesterday');
  expect(dayLabel(new Date(2026, 11, 1, 12, 0).toISOString(), now)).toBeNull();
});

it('greets by the hour', () => {
  expect([greeting(8), greeting(12), greeting(16), greeting(17)]).toEqual([
    'Good morning',
    'Good afternoon',
    'Good afternoon',
    'Good evening',
  ]);
});
