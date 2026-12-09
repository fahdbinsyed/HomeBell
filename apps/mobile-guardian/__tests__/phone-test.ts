import { COUNTRIES, defaultCountry, isValidPhone, toE164 } from '@/features/phone';

const [ksa, india] = COUNTRIES as [(typeof COUNTRIES)[0], (typeof COUNTRIES)[0]];

it('never guesses a country the parent did not choose', () => {
  expect(toE164('98765 43210', india)).toBe('+919876543210');
  expect(toE164('098765 43210', india)).toBe('+919876543210');
  expect(toE164('0551234567', ksa)).toBe('+966551234567');
  expect(toE164('55 123 4567', ksa)).toBe('+966551234567');
});

it('keeps a number typed in full', () => {
  expect(toE164('+1 555 010 0001', ksa)).toBe('+15550100001');
  expect(toE164('00919876543210', ksa)).toBe('+919876543210');
  expect(toE164('966551234567', ksa)).toBe('+966551234567');
  // An Indian mobile may itself start with 91.
  expect(toE164('9198765432', india)).toBe('+919198765432');
});

it('checks the length for pilot countries', () => {
  expect(isValidPhone('+966551234567')).toBe(true);
  expect(isValidPhone('+96655123456')).toBe(false);
  expect(isValidPhone('+919876543210')).toBe(true);
  expect(isValidPhone('+91987654321')).toBe(false);
  expect(isValidPhone('+15550100001')).toBe(true);
});

it('starts from the time zone', () => {
  expect(defaultCountry('Asia/Kolkata').code).toBe('+91');
  expect(defaultCountry('Asia/Riyadh').code).toBe('+966');
});

it('reads numbers typed on an Arabic or Tamil keyboard', () => {
  expect(toE164('٠٥٥١٢٣٤٥٦٧', ksa)).toBe('+966551234567');
  expect(toE164('+٩٦٦ ٥٥ ١٢٣ ٤٥٦٧', ksa)).toBe('+966551234567');
  expect(toE164('௯௮௭௬௫ ௪௩௨௧௦', india)).toBe('+919876543210');
});
