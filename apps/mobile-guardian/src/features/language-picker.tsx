import { useState } from 'react';
import { View } from 'react-native';
import { languageOf, t, type LanguageCode } from '@homebell/copy';
import { Banner, Chip, Text } from '@/ui/components';
import { chooseLanguage, directionPending, useLanguage } from './language';

/**
 * The language switch: each language under its own name. Hidden when only one language is offered (in real builds
 * that is English until Arabic and Tamil are reviewed). `onChosen` runs after the switch, e.g. to save it on the
 * server.
 */
export function LanguagePicker({
  codes,
  onChosen,
  title = true,
}: {
  codes: readonly LanguageCode[];
  onChosen?: (lang: LanguageCode) => void;
  title?: boolean;
}) {
  const current = useLanguage();
  const [busy, setBusy] = useState(false);
  if (codes.length < 2) return null;
  return (
    <View style={{ gap: 8 }} testID="language-picker">
      {title && <Text variant="label">{t('language.choose')}</Text>}
      <View
        accessibilityRole="radiogroup"
        accessibilityLabel={t('language.title')}
        style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}
      >
        {codes.map((code) => (
          <Chip
            key={code}
            label={languageOf(code).name}
            selected={code === current}
            disabled={busy}
            onPress={() => {
              if (code === current) return;
              setBusy(true);
              void chooseLanguage(code)
                .then(() => onChosen?.(code))
                .finally(() => setBusy(false));
            }}
          />
        ))}
      </View>
      {directionPending() && <Banner tone="info" message={t('language.reopen')} />}
    </View>
  );
}
