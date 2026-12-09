/**
 * HomeBell design tokens — single source for web (CSS variables via build) and React Native
 * (imported directly). Colours meet WCAG 2.2 AA for text on their paired surfaces.
 */
export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'brand';

export const palette = {
  teal: { 50: '#F2F8F7', 100: '#E3F0EE', 600: '#0E5E57', 700: '#0A4540' },
  /** Accent for the main pickup action. Text on it is always ink, never white. */
  amber: { 50: '#FFF1D6', 500: '#E59A1E', 600: '#8A5A00', 700: '#6B4600' },
  grey: {
    0: '#FFFFFF',
    50: '#F4F6F5',
    100: '#EEF1F0',
    200: '#DDE3E1',
    300: '#C9D2CF',
    600: '#5A6663',
    700: '#3D4845',
    900: '#17211F',
  },
  green: { 50: '#E3F3EA', 700: '#1F6B44' },
  blue: { 50: '#E5EEFA', 700: '#174C87' },
  red: { 50: '#FDE7E5', 600: '#B3261E', 700: '#9B1F18', 800: '#7A1A14' },
  brown: { 50: '#FDECDD', 700: '#8A4A12' },
} as const;

export interface ColorScheme {
  bg: string;
  surface: string;
  surfaceMuted: string;
  /** Hairline between rows inside a card. */
  line: string;
  rowHover: string;
  rowSelected: string;
  border: string;
  borderStrong: string;
  text: string;
  textMuted: string;
  textInverse: string;
  primary: string;
  primaryHover: string;
  primaryText: string;
  primarySoft: string;
  accent: string;
  accentText: string;
  focus: string;
  /** Large numbers. */
  warningStrong: string;
  dangerStrong: string;
  /** Text in a full alert card (longer than a pill). */
  dangerDeep: string;
  tones: Record<Tone, { fg: string; bg: string; border: string }>;
}

export const light: ColorScheme = {
  bg: palette.grey[50],
  surface: palette.grey[0],
  surfaceMuted: palette.grey[50],
  line: palette.grey[100],
  rowHover: '#F7FAF9',
  rowSelected: palette.teal[50],
  border: palette.grey[200],
  borderStrong: palette.grey[300],
  text: palette.grey[900],
  textMuted: palette.grey[600],
  textInverse: palette.grey[0],
  primary: palette.teal[600],
  primaryHover: palette.teal[700],
  primaryText: palette.grey[0],
  primarySoft: palette.teal[100],
  accent: palette.amber[500],
  accentText: palette.grey[900],
  focus: palette.teal[600],
  warningStrong: palette.amber[600],
  dangerStrong: palette.red[600],
  dangerDeep: palette.red[800],
  tones: {
    neutral: { fg: palette.grey[700], bg: palette.grey[100], border: palette.grey[100] },
    info: { fg: palette.blue[700], bg: palette.blue[50], border: palette.blue[50] },
    success: { fg: palette.green[700], bg: palette.green[50], border: palette.green[50] },
    warning: { fg: palette.amber[700], bg: palette.amber[50], border: palette.amber[50] },
    danger: { fg: palette.red[700], bg: palette.red[50], border: palette.red[50] },
    brand: { fg: palette.teal[700], bg: palette.teal[100], border: palette.teal[100] },
  },
};

/** Dark surfaces: the TV display only. */
export const dark: ColorScheme = {
  bg: '#0A2E2B',
  surface: '#123F3B',
  surfaceMuted: '#1B4A46',
  line: '#1B4A46',
  rowHover: '#1B4A46',
  rowSelected: '#1B4A46',
  border: '#2A5A55',
  borderStrong: '#3B6B66',
  text: '#FFFFFF',
  textMuted: '#A9C9C4',
  textInverse: '#0A2E2B',
  primary: palette.amber[500],
  primaryHover: '#F0AE42',
  primaryText: palette.grey[900],
  primarySoft: '#1B4A46',
  accent: palette.amber[500],
  accentText: palette.grey[900],
  focus: '#F0AE42',
  warningStrong: '#FFD68A',
  dangerStrong: '#FFC4BF',
  dangerDeep: '#FFC4BF',
  tones: {
    neutral: { fg: '#DDE7E5', bg: '#1B4A46', border: '#2A5A55' },
    info: { fg: '#B9D5F7', bg: '#173A5E', border: '#24507D' },
    success: { fg: '#9FE0BC', bg: '#14482F', border: '#1F6B44' },
    warning: { fg: '#FFD68A', bg: '#4A3508', border: '#6B4600' },
    danger: { fg: '#FFC4BF', bg: '#5A1E1A', border: '#7A2A24' },
    brand: { fg: '#BFE5DF', bg: '#1B4A46', border: '#2A5A55' },
  },
};

export const space = {
  0: 0,
  1: 4,
  2: 8,
  3: 12,
  4: 16,
  5: 20,
  6: 24,
  8: 32,
  10: 40,
  12: 48,
  16: 64,
} as const;
export const radius = { sm: 8, md: 10, lg: 16, xl: 18, '2xl': 20, full: 999 } as const;
export const font = {
  family: {
    sans: '"Plus Jakarta Sans Variable", "Noto Sans Arabic Variable", "Noto Sans Tamil Variable", ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif',
    mono: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace',
  },
  size: { xs: 12, sm: 14, md: 16, lg: 18, xl: 22, '2xl': 28, '3xl': 36, display: 64 },
  weight: { regular: '400', medium: '500', semibold: '600', bold: '700', extrabold: '800' },
} as const;
/** Minimum touch target (dp / px) — WCAG 2.5.8 + platform guidance. */
export const touchTarget = 48;

/** State → tone mapping shared by every app (badges, queue cards, banners). */
export const stateTone = {
  pickup: {
    requested: 'info',
    sent_out: 'warning',
    acknowledged: 'success',
    cancelled: 'neutral',
    exception: 'danger',
    resolved: 'neutral',
  },
  guardian: {
    pending_activation: 'info',
    active: 'success',
    blocked: 'danger',
    deactivated: 'neutral',
    revoked: 'neutral',
    expired: 'warning',
  },
  tenant: {
    draft: 'neutral',
    trial: 'info',
    pilot_free: 'brand',
    active_paid: 'success',
    manual_override: 'brand',
    suspended: 'warning',
    deactivated: 'danger',
    cancelled: 'danger',
    offboarding: 'neutral',
    expired: 'warning',
  },
  invitation: { pending: 'info', redeemed: 'success', expired: 'warning', revoked: 'neutral' },
  seat: { available: 'success', assigned: 'info', expired: 'neutral', voided: 'danger' },
  device: { active: 'success', revoked: 'neutral', transferred_out: 'neutral' },
  display: { pairing: 'info', active: 'success', revoked: 'neutral' },
  membership: { invited: 'info', active: 'success', deactivated: 'neutral' },
  student: { active: 'success', inactive: 'neutral' },
  eligibility: { eligible: 'success', hold: 'warning', not_eligible: 'neutral' },
  operationalMode: {
    setup: 'neutral',
    full: 'success',
    read_only: 'warning',
    blocked: 'danger',
    export_only: 'neutral',
  },
} as const satisfies Record<string, Record<string, Tone>>;

export const toneOf = (group: keyof typeof stateTone, value: string): Tone =>
  (stateTone[group] as Record<string, Tone>)[value] ?? 'neutral';
