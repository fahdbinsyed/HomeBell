// Expo config: app.json as is, except for the UAT app (APP_VARIANT=uat, set by the uat-* profiles in eas.json).
//
// The UAT app is a separate app ("HomeBell UAT", com.neuxplus.homebell.uat) so testers' installs never clash with
// the real app, and a UAT build can only reach the staging API. It needs, at build time:
//   HB_UAT_API_URL    staging API origin, e.g. https://api.staging.example.com
//   HB_UAT_LINK_HOST  host that serves the sign-in and invitation links, e.g. links.staging.example.com
//   GOOGLE_SERVICES_JSON  path to the Firebase google-services.json for com.neuxplus.homebell.uat (an EAS file
//                         variable; Android push). Not needed for iOS: it pushes through APNs directly.
// Runbook: docs/runbooks/uat-app.md

const fs = require('node:fs');
const path = require('node:path');

/** The Firebase file for Android push: the EAS file variable, or a local copy (gitignored). */
function googleServicesFile() {
  const fromEnv = (process.env.GOOGLE_SERVICES_JSON ?? '').trim();
  if (fromEnv) return fromEnv;
  const local = path.join(__dirname, 'google-services.json');
  if (fs.existsSync(local)) return './google-services.json';
  // An Android build without it would install fine and never get push, so stop it here.
  if (process.env.EAS_BUILD_PLATFORM === 'android') {
    throw new Error(
      'APP_VARIANT=uat on Android needs GOOGLE_SERVICES_JSON, the Firebase google-services.json (see docs/runbooks/uat-app.md)',
    );
  }
  return undefined;
}

/** @param {{ config: import('expo/config').ExpoConfig }} ctx */
module.exports = ({ config }) => {
  if (process.env.APP_VARIANT !== 'uat') return config;

  const apiUrl = (process.env.HB_UAT_API_URL ?? '').trim().replace(/\/+$/, '');
  const linkHost = (process.env.HB_UAT_LINK_HOST ?? '').trim().toLowerCase();
  if (!/^https:\/\/[a-z0-9.-]+(:\d+)?$/.test(apiUrl)) {
    throw new Error(
      'APP_VARIANT=uat needs HB_UAT_API_URL, an https origin such as https://api.staging.example.com',
    );
  }
  if (!/^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(linkHost)) {
    throw new Error(
      'APP_VARIANT=uat needs HB_UAT_LINK_HOST, a host name such as links.staging.example.com',
    );
  }

  const id = 'com.neuxplus.homebell.uat';
  return {
    ...config,
    name: 'HomeBell UAT',
    scheme: 'homebell-uat',
    ios: { ...config.ios, bundleIdentifier: id, associatedDomains: [`applinks:${linkHost}`] },
    android: {
      ...config.android,
      package: id,
      googleServicesFile: googleServicesFile(),
      intentFilters: (config.android?.intentFilters ?? []).map((f) => ({
        ...f,
        data: (f.data ?? []).map((d) => (d.host ? { ...d, host: linkHost } : d)),
      })),
    },
    extra: { ...config.extra, apiMode: 'real', apiBaseUrl: apiUrl, linkHost },
  };
};
