import path from 'node:path';
import type { NextConfig } from 'next';

const config: NextConfig = {
  // Container images run `node server.js` from the standalone build; the root is the monorepo so shared
  // workspace packages are traced too.
  output: 'standalone',
  outputFileTracingRoot: path.resolve(process.cwd(), '../..'), // next runs from apps/<app>
  reactStrictMode: true,
  // The floating Next.js dev badge covers the sidebar user and the display footer in demos.
  devIndicators: false,
  transpilePackages: [
    '@homebell/ui-web',
    '@homebell/web-core',
    '@homebell/mocks',
    '@homebell/contracts',
    '@homebell/api-client',
    '@homebell/copy',
    '@homebell/design-tokens',
    '@homebell/client-services',
  ],
  poweredByHeader: false,
  // `/` redirects here rather than in a page that calls redirect(): React's dev performance tracks
  // throw "cannot have a negative time stamp" for a page component whose render is cut short.
  async redirects() {
    return [{ source: '/', destination: '/tenants', permanent: false }];
  },
  async headers() {
    return [
      {
        source: '/(.*)',
        headers: [
          { key: 'X-Content-Type-Options', value: 'nosniff' },
          { key: 'Referrer-Policy', value: 'strict-origin-when-cross-origin' },
          { key: 'X-Frame-Options', value: 'DENY' },
          { key: 'Permissions-Policy', value: 'camera=(), microphone=(), geolocation=()' },
        ],
      },
    ];
  },
};

export default config;
