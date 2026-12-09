import { useMemo } from 'react';
import { View } from 'react-native';
import { create } from 'qrcode';
import Svg, { Path } from 'react-native-svg';

/** Drawn on the phone: the secret in it is never sent to an image service. */
export function QrCode({
  value,
  size = 260,
  label,
}: {
  value: string;
  size?: number;
  label: string;
}) {
  const { d, side } = useMemo(() => {
    const { modules } = create(value, { errorCorrectionLevel: 'M' });
    let path = '';
    for (let y = 0; y < modules.size; y++)
      for (let x = 0; x < modules.size; x++)
        if (modules.get(y, x)) path += `M${x + 4} ${y + 4}h1v1h-1z`;
    return { d: path, side: modules.size + 8 };
  }, [value]);
  return (
    <View
      accessible
      accessibilityRole="image"
      accessibilityLabel={label}
      style={{ alignSelf: 'center', backgroundColor: '#FFFFFF', borderRadius: 12 }}
    >
      <Svg width={size} height={size} viewBox={`0 0 ${side} ${side}`}>
        <Path d={d} fill="#0E121A" />
      </Svg>
    </View>
  );
}
