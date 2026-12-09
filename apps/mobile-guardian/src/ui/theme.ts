import {
  font,
  light,
  radius,
  space,
  touchTarget,
  type ColorScheme,
  type Tone,
} from '@homebell/design-tokens';

export interface Theme {
  c: ColorScheme;
  space: typeof space;
  radius: typeof radius;
  font: typeof font;
  touchTarget: number;
  tone: (t: Tone) => { fg: string; bg: string; border: string };
}

export function useTheme(): Theme {
  // The app is light only, as in the mockup (docs/architecture/13-mockup-gap-plan.md, decision 3).
  const c = light;
  return { c, space, radius, font, touchTarget, tone: (t) => c.tones[t] };
}
