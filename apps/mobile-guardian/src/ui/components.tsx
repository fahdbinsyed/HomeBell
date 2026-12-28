import { forwardRef, useState, type ReactNode } from 'react';
import {
  ActivityIndicator,
  Pressable,
  ScrollView,
  StyleSheet,
  Text as RNText,
  TextInput,
  View,
  type TextInputProps,
  type TextProps,
  type TextStyle,
  type StyleProp,
  type ViewStyle,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { toneOf, type Tone } from '@homebell/design-tokens';
import { t, toAsciiDigits } from '@homebell/copy';
import { fontFamily } from './font-family';
import { Icon, type IconName } from './icons';
import { useTheme } from './theme';

type TextVariant = 'title' | 'heading' | 'body' | 'muted' | 'small' | 'label';
export function Text({ variant = 'body', style, ...rest }: TextProps & { variant?: TextVariant }) {
  const { c } = useTheme();
  const variants: Record<TextVariant, TextStyle> = {
    title: { fontSize: 24, fontWeight: '800', color: c.text },
    heading: { fontSize: 16, fontWeight: '800', color: c.text },
    body: { fontSize: 15, fontWeight: '400', color: c.text },
    muted: { fontSize: 14, fontWeight: '400', color: c.textMuted },
    small: { fontSize: 12, fontWeight: '400', color: c.textMuted },
    label: { fontSize: 14, fontWeight: '700', color: c.text },
  };
  // The weight is turned into a font family, so `fontWeight` in a style keeps working on Android.
  const { fontWeight, ...flat } = StyleSheet.flatten([variants[variant], style]) as TextStyle;
  return (
    <RNText
      maxFontSizeMultiplier={1.6}
      style={[
        {
          includeFontPadding: false,
          fontFamily: fontFamily(fontWeight as string | undefined),
          // Unset means the real left even in right-to-left; 'left' means "start" (Expo localization guide).
          textAlign: 'left',
        },
        flat,
      ]}
      {...rest}
    />
  );
}

export function Screen({
  children,
  scroll = true,
  header,
  footer,
  surface = false,
  testID,
  contentStyle,
}: {
  children: ReactNode;
  scroll?: boolean;
  /** The `Header` bar; without it the content starts below the status bar. */
  header?: ReactNode;
  footer?: ReactNode;
  /** White background (sign-in) instead of grey. */
  surface?: boolean;
  testID?: string;
  contentStyle?: ViewStyle;
}) {
  const { c } = useTheme();
  const body = (
    <View
      style={[
        { flexGrow: 1, paddingHorizontal: 20, paddingVertical: header ? 16 : 24, gap: 14 },
        contentStyle,
      ]}
    >
      {children}
    </View>
  );
  return (
    <SafeAreaView
      edges={header ? ['bottom', 'left', 'right'] : ['top', 'bottom', 'left', 'right']}
      style={{ flex: 1, backgroundColor: surface ? c.surface : c.bg }}
      testID={testID}
    >
      {header}
      {scroll ? (
        <ScrollView
          contentContainerStyle={{ flexGrow: 1 }}
          keyboardShouldPersistTaps="handled"
          keyboardDismissMode="on-drag"
        >
          {body}
        </ScrollView>
      ) : (
        <View style={{ flex: 1 }}>{body}</View>
      )}
      {footer && (
        <View style={{ paddingHorizontal: 20, paddingTop: 8, paddingBottom: 20, gap: 10 }}>
          {footer}
        </View>
      )}
    </SafeAreaView>
  );
}

type ButtonVariant = 'primary' | 'accent' | 'secondary' | 'ghost' | 'danger' | 'dangerGhost';
export function Button({
  title,
  onPress,
  variant = 'primary',
  size = 'lg',
  icon,
  disabled,
  loading,
  accessibilityHint,
  testID,
  style,
}: {
  title: string;
  onPress: () => void;
  variant?: ButtonVariant;
  /** `lg`: main action of a screen. `md`: inside a card. */
  size?: 'md' | 'lg';
  icon?: IconName;
  disabled?: boolean;
  loading?: boolean;
  accessibilityHint?: string;
  testID?: string;
  style?: ViewStyle;
}) {
  const { c } = useTheme();
  const off = disabled || loading;
  const look: Record<ButtonVariant, { bg: string; fg: string }> = {
    primary: { bg: c.primary, fg: c.primaryText },
    accent: { bg: c.accent, fg: c.accentText },
    secondary: { bg: c.surface, fg: c.text },
    ghost: { bg: 'transparent', fg: c.primary },
    danger: { bg: c.tones.danger.bg, fg: c.tones.danger.fg },
    dangerGhost: { bg: 'transparent', fg: c.dangerStrong },
  };
  const { bg, fg } = look[variant];
  const quiet = variant === 'ghost' || variant === 'dangerGhost';
  return (
    <Pressable
      testID={testID}
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityHint={accessibilityHint}
      accessibilityState={{ disabled: !!off, busy: !!loading }}
      disabled={off}
      onPress={onPress}
      style={({ pressed }) => [
        {
          minHeight: size === 'md' || quiet ? 48 : 54,
          borderRadius: 14,
          backgroundColor: bg,
          flexDirection: 'row',
          gap: 8,
          alignItems: 'center',
          justifyContent: 'center',
          paddingHorizontal: 16,
          borderWidth: variant === 'secondary' ? 1.5 : 0,
          borderColor: c.borderStrong,
          opacity: off ? 0.5 : pressed ? 0.85 : 1,
        },
        style,
      ]}
    >
      {loading ? (
        <ActivityIndicator color={fg} />
      ) : (
        <>
          {icon && <Icon name={icon} size={18} color={fg} />}
          <Text
            style={{
              color: fg,
              fontSize: quiet ? 14 : size === 'md' ? 15 : 16,
              fontWeight: quiet || size === 'md' ? '700' : '800',
              textAlign: 'center',
              flexShrink: 1,
            }}
            maxFontSizeMultiplier={1.4}
          >
            {title}
          </Text>
        </>
      )}
    </Pressable>
  );
}

export function Card({
  children,
  onPress,
  style,
  accessibilityLabel,
  disabled,
  testID,
}: {
  children: ReactNode;
  onPress?: () => void;
  disabled?: boolean;
  style?: StyleProp<ViewStyle>;
  accessibilityLabel?: string;
  testID?: string;
}) {
  const { c } = useTheme();
  const s: ViewStyle = {
    backgroundColor: c.surface,
    borderRadius: 20,
    borderWidth: 1,
    borderColor: c.border,
    padding: 16,
    gap: 8,
  };
  if (!onPress)
    return (
      <View style={[s, style]} testID={testID}>
        {children}
      </View>
    );
  return (
    <Pressable
      testID={testID}
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      accessibilityState={{ disabled: !!disabled }}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [s, style, pressed && { opacity: 0.8 }]}
    >
      {children}
    </Pressable>
  );
}

export function Badge({ tone = 'neutral', label }: { tone?: Tone; label: string }) {
  const { tone: t } = useTheme();
  const x = t(tone);
  return (
    <View
      style={{
        alignSelf: 'flex-start',
        backgroundColor: x.bg,
        borderRadius: 999,
        paddingHorizontal: 10,
        paddingVertical: 4,
      }}
    >
      <Text style={{ color: x.fg, fontSize: 12, fontWeight: '700' }}>{label}</Text>
    </View>
  );
}
export const StateBadge = ({
  group,
  value,
  label,
}: {
  group: Parameters<typeof toneOf>[0];
  value: string;
  label: string;
}) => <Badge tone={toneOf(group, value)} label={label} />;

export function Banner({
  tone = 'info',
  title,
  message,
  action,
}: {
  tone?: Tone;
  title?: string;
  message: string;
  action?: ReactNode;
}) {
  const { tone: t } = useTheme();
  const x = t(tone);
  return (
    <View
      accessible
      accessibilityRole={tone === 'danger' || tone === 'warning' ? 'alert' : 'summary'}
      style={{
        backgroundColor: x.bg,
        borderRadius: 14,
        paddingHorizontal: 14,
        paddingVertical: 12,
        gap: 2,
      }}
    >
      {title && <Text style={{ color: x.fg, fontWeight: '700', fontSize: 14 }}>{title}</Text>}
      <Text style={{ color: x.fg, fontSize: 13, lineHeight: 19 }}>{message}</Text>
      {action}
    </View>
  );
}

export const Field = forwardRef<
  React.ComponentRef<typeof TextInput>,
  TextInputProps & { label: string; error?: string | null; hint?: string }
>(function Field({ label, error, hint, style, ...rest }, ref) {
  const { c } = useTheme();
  return (
    <View style={{ gap: 6 }}>
      <Text style={{ fontSize: 13, fontWeight: '600', color: c.textMuted }}>{label}</Text>
      <TextInput
        ref={ref}
        accessibilityLabel={label}
        placeholderTextColor={c.textMuted}
        maxFontSizeMultiplier={1.6}
        style={[
          {
            minHeight: 52,
            borderWidth: 1.5,
            borderColor: error ? c.tones.danger.fg : c.borderStrong,
            borderRadius: 12,
            paddingHorizontal: 14,
            fontSize: 16,
            fontFamily: fontFamily('600'),
            color: c.text,
            backgroundColor: c.surface,
          },
          style,
        ]}
        {...rest}
      />
      {error ? (
        <Text variant="small" style={{ color: c.tones.danger.fg }} accessibilityLiveRegion="polite">
          {error}
        </Text>
      ) : hint ? (
        <Text variant="small">{hint}</Text>
      ) : null}
    </View>
  );
});

/**
 * Six boxes drawn over one input: a single field keeps platform OTP autofill (iOS oneTimeCode, Android
 * sms-otp), pasting and screen readers working. Digits always run left to right.
 */
export function OtpField({
  value,
  onChange,
  testID,
}: {
  value: string;
  onChange: (v: string) => void;
  testID?: string;
}) {
  const { c } = useTheme();
  const [focused, setFocused] = useState(false);
  return (
    <View style={{ gap: 8 }}>
      <Text style={{ fontSize: 13, fontWeight: '600', color: c.textMuted }}>
        {t('app.ui.otpA11y')}
      </Text>
      <View style={{ height: 52, direction: 'ltr' }}>
        <View
          pointerEvents="none"
          importantForAccessibility="no-hide-descendants"
          accessibilityElementsHidden
          style={{ flexDirection: 'row', justifyContent: 'space-between' }}
        >
          {Array.from({ length: 6 }, (_, i) => (
            <View
              key={i}
              style={{
                width: 44,
                height: 52,
                borderRadius: 12,
                borderWidth: 1.5,
                borderColor:
                  focused && i === Math.min(value.length, 5) ? c.primary : c.borderStrong,
                backgroundColor: c.surface,
                alignItems: 'center',
                justifyContent: 'center',
              }}
            >
              <Text style={{ fontSize: 22, fontWeight: '800' }} maxFontSizeMultiplier={1.2}>
                {value[i] ?? ''}
              </Text>
            </View>
          ))}
        </View>
        <TextInput
          testID={testID}
          accessibilityLabel={t('app.ui.otpA11y')}
          value={value}
          onChangeText={(t) => onChange(toAsciiDigits(t).replace(/\D/g, '').slice(0, 6))}
          onFocus={() => setFocused(true)}
          onBlur={() => setFocused(false)}
          keyboardType="number-pad"
          textContentType="oneTimeCode"
          autoComplete="sms-otp"
          maxLength={6}
          autoFocus
          caretHidden
          selectionColor="transparent"
          underlineColorAndroid="transparent"
          // Android still draws the text of a transparent input, over the first box; only opacity hides it.
          style={{
            opacity: 0,
            position: 'absolute',
            top: 0,
            start: 0,
            end: 0,
            height: 52,
            padding: 0,
            color: 'transparent',
            backgroundColor: 'transparent',
          }}
        />
      </View>
    </View>
  );
}

const AVATARS = [
  { bg: '#E5EEFA', fg: '#1D5FA8' },
  { bg: '#EAF4E4', fg: '#2F6B1F' },
  { bg: '#FDECDD', fg: '#8A4A12' },
  { bg: '#E3F0EE', fg: '#0E5E57' },
] as const;

export const initials = (name: string) => {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const first = [...(parts[0] ?? '')][0] ?? '';
  const last = parts.length > 1 ? ([...parts[parts.length - 1]!][0] ?? '') : '';
  return (first + last).toUpperCase();
};

/** Initials in a coloured circle. `index` is the person's place in their list. */
export function Avatar({
  name,
  index,
  size = 44,
  muted,
}: {
  name: string;
  index: number;
  size?: number;
  muted?: boolean;
}) {
  const { c } = useTheme();
  const look = muted ? c.tones.neutral : AVATARS[Math.max(0, index) % AVATARS.length]!;
  return (
    <View
      accessibilityElementsHidden
      importantForAccessibility="no-hide-descendants"
      style={{
        width: size,
        height: size,
        borderRadius: size / 2,
        backgroundColor: look.bg,
        alignItems: 'center',
        justifyContent: 'center',
      }}
    >
      <Text
        style={{
          color: look.fg,
          fontWeight: '800',
          fontSize: size >= 46 ? 14 : size > 40 ? 15 : 13,
        }}
        maxFontSizeMultiplier={1}
      >
        {initials(name)}
      </Text>
    </View>
  );
}

/** Teal square with the bell. */
export function Logo({ size = 64 }: { size?: number }) {
  const { c } = useTheme();
  return (
    <View
      accessible
      accessibilityRole="image"
      accessibilityLabel={t('app.ui.logoA11y')}
      style={{
        width: size,
        height: size,
        borderRadius: size >= 64 ? 20 : 10,
        backgroundColor: c.primary,
        alignItems: 'center',
        justifyContent: 'center',
      }}
    >
      <Icon name="bell" size={size >= 64 ? 32 : 20} color={c.primaryText} />
    </View>
  );
}

/** Square tick used for a choice inside a row or card. */
export function CheckMark({ on, size = 26 }: { on: boolean; size?: number }) {
  const { c } = useTheme();
  return (
    <View
      style={{
        width: size,
        height: size,
        borderRadius: size > 24 ? 8 : 5,
        alignItems: 'center',
        justifyContent: 'center',
        backgroundColor: on ? c.primary : c.surface,
        borderWidth: on ? 0 : 2,
        borderColor: c.borderStrong,
      }}
    >
      {on && <Icon name="check" size={size > 24 ? 16 : 13} strokeWidth={3} color={c.primaryText} />}
    </View>
  );
}

/** One choice out of a few. */
export function Chip({
  label,
  selected,
  onPress,
  disabled,
}: {
  label: string;
  selected: boolean;
  onPress: () => void;
  disabled?: boolean;
}) {
  const { c } = useTheme();
  return (
    <Pressable
      accessibilityRole="radio"
      accessibilityLabel={label}
      accessibilityState={{ checked: selected, disabled: !!disabled }}
      disabled={disabled}
      onPress={onPress}
      hitSlop={4}
      style={({ pressed }) => ({
        minHeight: 40,
        paddingHorizontal: 12,
        borderRadius: 10,
        borderWidth: 1.5,
        borderColor: selected ? c.primary : c.borderStrong,
        backgroundColor: selected ? c.primarySoft : c.surface,
        justifyContent: 'center',
        opacity: pressed ? 0.8 : 1,
      })}
    >
      <Text
        style={{
          fontSize: 13,
          fontWeight: selected ? '800' : '700',
          color: selected ? c.primary : c.text,
        }}
      >
        {label}
      </Text>
    </Pressable>
  );
}

export function LoadingView({ label = t('common.loading') }: { label?: string }) {
  const { c } = useTheme();
  return (
    <View
      accessibilityRole="progressbar"
      accessibilityLabel={label}
      style={{
        flex: 1,
        alignItems: 'center',
        justifyContent: 'center',
        padding: 32,
        gap: 12,
        backgroundColor: c.bg,
      }}
    >
      <ActivityIndicator size="large" color={c.primary} />
      <Text variant="muted">{label}</Text>
    </View>
  );
}

export function EmptyState({
  title,
  message,
  action,
}: {
  title: string;
  message?: string;
  action?: ReactNode;
}) {
  const { c } = useTheme();
  return (
    <View
      style={{
        alignItems: 'center',
        gap: 8,
        padding: 24,
        borderRadius: 20,
        borderWidth: 1,
        borderStyle: 'dashed',
        borderColor: c.borderStrong,
      }}
    >
      <Text variant="heading" style={{ textAlign: 'center' }}>
        {title}
      </Text>
      {message && (
        <Text variant="muted" style={{ textAlign: 'center' }}>
          {message}
        </Text>
      )}
      {action}
    </View>
  );
}

export function ErrorView({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <View style={{ gap: 12 }}>
      <Banner tone="danger" title={t('app.ui.somethingWrong')} message={message} />
      {onRetry && <Button title={t('common.tryAgain')} variant="secondary" onPress={onRetry} />}
    </View>
  );
}

export function Row({ children, style }: { children: ReactNode; style?: ViewStyle }) {
  return (
    <View style={[{ flexDirection: 'row', alignItems: 'center', gap: 8 }, style]}>{children}</View>
  );
}
