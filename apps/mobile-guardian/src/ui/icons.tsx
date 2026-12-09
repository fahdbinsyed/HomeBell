import type { ColorValue } from 'react-native';
import Svg, { Circle, Path, Rect } from 'react-native-svg';

export type IconName =
  'back' | 'bell' | 'check' | 'chevron' | 'clock' | 'home' | 'phone' | 'user' | 'users';

const SHAPES: Record<IconName, React.ReactNode> = {
  back: <Path d="M15 18l-6-6 6-6" />,
  bell: (
    <>
      <Path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9" />
      <Path d="M10.3 21a1.94 1.94 0 0 0 3.4 0" />
    </>
  ),
  check: <Path d="M20 6 9 17l-5-5" />,
  chevron: <Path d="M9 18l6-6-6-6" />,
  clock: (
    <>
      <Circle cx="12" cy="12" r="9" />
      <Path d="M12 7v5l3 2" />
    </>
  ),
  home: <Path d="M3 11 12 3l9 8v10H3z" />,
  phone: (
    <>
      <Rect x="6" y="2" width="12" height="20" rx="2" />
      <Path d="M11 18h2" />
    </>
  ),
  user: (
    <>
      <Circle cx="12" cy="8" r="4" />
      <Path d="M4 21a8 8 0 0 1 16 0" />
    </>
  ),
  users: (
    <>
      <Circle cx="9" cy="8" r="3" />
      <Circle cx="17" cy="9" r="2.5" />
      <Path d="M3 20a6 6 0 0 1 12 0M14 20a4 4 0 0 1 7 0" />
    </>
  ),
};

/** Decorative line icon; the control around it carries the accessible label. */
export function Icon({
  name,
  size = 22,
  color,
  strokeWidth = 2,
}: {
  name: IconName;
  size?: number;
  color: ColorValue;
  strokeWidth?: number;
}) {
  return (
    <Svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke={color}
      strokeWidth={strokeWidth}
      strokeLinecap="round"
      strokeLinejoin="round"
      accessibilityElementsHidden
      importantForAccessibility="no-hide-descendants"
    >
      {SHAPES[name]}
    </Svg>
  );
}
