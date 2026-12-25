import { StatusBar } from 'expo-status-bar';
import { createContext, useContext, useMemo, type ReactNode } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { SafeAreaInsetsContext, useSafeAreaInsets } from 'react-native-safe-area-context';
import { getAppConfig } from '../config/appConfig';
import { testIds } from '../test/testIds';
import { fonts } from '../theme';
import { resolveEnvBannerLabel } from './envBannerLabel';

export const ENV_BANNER_HEIGHT = 28;
export const ENV_BANNER_AMBER = '#FBBF24';
export const ENV_BANNER_INK = '#111111';

// Keyboard coordinates are window-relative. The native header starts below
// this banner and its safe area, both outside of the navigator.
const BannerOffsetContext = createContext(0);

export function useEnvBannerOffset() {
  return useContext(BannerOffsetContext);
}

type Props = {
  children: ReactNode;
};

export function EnvBanner({ children }: Props) {
  const insets = useSafeAreaInsets();
  const label = resolveEnvBannerLabel(getAppConfig().appEnv);
  const contentInsets = useMemo(() => ({ ...insets, top: 0 }), [insets]);
  if (label == null) {
    return children;
  }

  return (
    <View style={styles.column}>
      <View pointerEvents="none" style={[styles.notch, { height: insets.top }]} />
      <View testID={testIds.envBanner} pointerEvents="none" style={styles.bar}>
        <Text accessibilityRole="text" style={styles.label}>
          {label}
        </Text>
      </View>
      <StatusBar style="dark" />
      <SafeAreaInsetsContext.Provider value={contentInsets}>
        <BannerOffsetContext.Provider value={insets.top + ENV_BANNER_HEIGHT}>
          <View style={styles.column}>{children}</View>
        </BannerOffsetContext.Provider>
      </SafeAreaInsetsContext.Provider>
    </View>
  );
}

const styles = StyleSheet.create({
  column: {
    flex: 1,
  },
  notch: {
    backgroundColor: ENV_BANNER_AMBER,
  },
  bar: {
    height: ENV_BANNER_HEIGHT,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ENV_BANNER_AMBER,
  },
  label: {
    fontFamily: fonts.bodySemi,
    fontSize: 11,
    lineHeight: 14,
    letterSpacing: 1.6,
    textTransform: 'uppercase',
    color: ENV_BANNER_INK,
  },
});
