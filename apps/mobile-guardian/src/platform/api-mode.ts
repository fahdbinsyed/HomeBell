import Constants from 'expo-constants';

const extra = (Constants.expoConfig?.extra ?? {}) as { apiMode?: string };

/** 'real' talks to the HomeBell API; 'mock' (the default) runs on the in-app mock data. */
export const API_MODE: 'real' | 'mock' =
  (process.env.EXPO_PUBLIC_HB_API_MODE ?? extra.apiMode ?? 'mock') === 'real' ? 'real' : 'mock';
