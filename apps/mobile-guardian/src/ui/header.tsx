import { router } from 'expo-router';
import { I18nManager, Pressable, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { Text } from './components';
import { Icon } from './icons';
import { useTheme } from './theme';
import { t } from '@homebell/copy';

/** White bar with a square back button, as on the mockup's inner screens. */
export function Header({
  title,
  subtitle,
  onBack,
}: {
  title: string;
  subtitle?: string;
  onBack?: () => void;
}) {
  const { c } = useTheme();
  return (
    <SafeAreaView
      edges={['top']}
      style={{
        paddingVertical: 20,
        paddingHorizontal: 20,
        flexDirection: 'row',
        alignItems: 'center',
        gap: 12,
        backgroundColor: c.surface,
        borderBottomWidth: 1,
        borderBottomColor: c.border,
      }}
    >
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={t('common.back')}
        hitSlop={4}
        onPress={onBack ?? (() => (router.canGoBack() ? router.back() : router.replace('/')))}
        style={({ pressed }) => ({
          width: 44,
          height: 44,
          borderRadius: 12,
          alignItems: 'center',
          justifyContent: 'center',
          backgroundColor: c.bg,
          opacity: pressed ? 0.7 : 1,
          transform: [{ scaleX: I18nManager.isRTL ? -1 : 1 }],
        })}
      >
        <Icon name="back" size={20} color={c.text} strokeWidth={2.2} />
      </Pressable>
      <View style={{ flex: 1 }}>
        <Text
          accessibilityRole="header"
          style={{ fontSize: subtitle ? 17 : 18, fontWeight: '800' }}
        >
          {title}
        </Text>
        {subtitle && (
          <Text variant="small" style={{ fontWeight: '600' }}>
            {subtitle}
          </Text>
        )}
      </View>
    </SafeAreaView>
  );
}
