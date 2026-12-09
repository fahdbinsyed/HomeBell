import { useEffect, useState } from 'react';
import { I18nManager } from 'react-native';
import { LocaleProvider, Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { SessionProvider } from '@/services/session';
import { startLanguage, useLanguage } from '@/features/language';
import { LanguageSync } from '@/features/language-sync';
import { MockStoreSheetHost } from '@/features/mock-store-sheet';
import { PushBannerHost } from '@/features/push-banner';
import { useAppFonts } from '@/ui/fonts';
import { useTheme } from '@/ui/theme';

function Navigator() {
  const { c } = useTheme();
  // A new language redraws every screen (the session and its data stay; the screen stack starts again).
  const language = useLanguage();
  return (
    <>
      <StatusBar style="dark" />
      <LanguageSync />
      <Stack
        key={language}
        screenOptions={{
          headerShown: false,
          contentStyle: { backgroundColor: c.bg },
        }}
      />
      <PushBannerHost />
      <MockStoreSheetHost />
    </>
  );
}

/** The saved language and its layout direction; false while the app restarts to change direction. */
function useLanguageReady(): boolean {
  const [ready, setReady] = useState(false);
  useEffect(() => {
    let live = true;
    startLanguage()
      .then((ok) => live && ok && setReady(true))
      .catch(() => live && setReady(true));
    return () => {
      live = false;
    };
  }, []);
  return ready;
}

export default function RootLayout() {
  const [fontsLoaded, fontsError] = useAppFonts();
  const languageReady = useLanguageReady();
  if ((!fontsLoaded && !fontsError) || !languageReady) return null;
  return (
    <SafeAreaProvider>
      <LocaleProvider direction={I18nManager.isRTL ? 'rtl' : 'ltr'}>
        <SessionProvider>
          <Navigator />
        </SessionProvider>
      </LocaleProvider>
    </SafeAreaProvider>
  );
}
