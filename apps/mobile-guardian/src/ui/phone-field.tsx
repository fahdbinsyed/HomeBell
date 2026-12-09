import { useState } from 'react';
import { Pressable, TextInput, View } from 'react-native';
import { COUNTRIES, type Country } from '@/features/phone';
import { Chip, Text } from './components';
import { fontFamily } from './font-family';
import { useTheme } from './theme';
import { t } from '@homebell/copy';

/** Mobile number with the country-code box. Always left to right, also in Arabic. */
export function PhoneField({
  label,
  value,
  onChange,
  country,
  onCountry,
  hint,
  editable = true,
  testID,
}: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  country: Country;
  onCountry: (c: Country) => void;
  hint?: string;
  editable?: boolean;
  testID?: string;
}) {
  const { c } = useTheme();
  const [open, setOpen] = useState(false);
  // A number typed with its own country code does not use the box.
  const own = /^\s*(\+|00)/.test(value);
  return (
    <View style={{ gap: 8 }}>
      <Text style={{ fontSize: 13, fontWeight: '600', color: c.textMuted }}>{label}</Text>
      <View style={{ flexDirection: 'row', gap: 8, direction: 'ltr' }}>
        {!own && (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={t('app.phoneField.countryA11y', {
              code: country.code,
              name: t(`app.country.${country.key}`),
            })}
            accessibilityState={{ expanded: open, disabled: !editable }}
            disabled={!editable}
            onPress={() => setOpen((o) => !o)}
            style={{
              minHeight: 52,
              paddingHorizontal: 14,
              borderWidth: 1.5,
              borderColor: open ? c.primary : c.borderStrong,
              borderRadius: 12,
              justifyContent: 'center',
              backgroundColor: c.bg,
            }}
          >
            <Text style={{ fontSize: 16, fontWeight: '700' }}>{country.code}</Text>
          </Pressable>
        )}
        <TextInput
          testID={testID}
          accessibilityLabel={label}
          value={value}
          onChangeText={onChange}
          editable={editable}
          keyboardType="phone-pad"
          textContentType="telephoneNumber"
          autoComplete="tel"
          maxFontSizeMultiplier={1.6}
          style={{
            flex: 1,
            minHeight: 52,
            borderWidth: 1.5,
            borderColor: c.borderStrong,
            borderRadius: 12,
            paddingHorizontal: 14,
            fontSize: 17,
            fontFamily: fontFamily('600'),
            textAlign: 'left',
            // Codes and phone numbers read left to right in every language.
            writingDirection: 'ltr',
            color: c.text,
            backgroundColor: c.surface,
          }}
        />
      </View>
      {open && !own && (
        <View
          accessibilityRole="radiogroup"
          style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}
        >
          {COUNTRIES.map((x) => (
            <Chip
              key={x.code}
              label={`${t(`app.country.${x.key}`)} ${x.code}`}
              selected={x.code === country.code}
              onPress={() => {
                onCountry(x);
                setOpen(false);
              }}
            />
          ))}
        </View>
      )}
      {hint && <Text variant="small">{hint}</Text>}
    </View>
  );
}
