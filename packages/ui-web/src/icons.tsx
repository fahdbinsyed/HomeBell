import type { ReactNode } from 'react';

/** Menu icons: 24px grid, 1.8px strokes, drawn in the text colour. Decorative: always next to a label. */
const ICONS = {
  queue: (
    <>
      <path d="M18 8a6 6 0 0 0-12 0c0 6-3 8-3 8h18s-3-2-3-8" />
      <path d="M10.3 20a2 2 0 0 0 3.4 0" />
    </>
  ),
  overview: (
    <>
      <rect x="3.5" y="3.5" width="7" height="9" rx="1.8" />
      <rect x="13.5" y="3.5" width="7" height="5" rx="1.8" />
      <rect x="13.5" y="11.5" width="7" height="9" rx="1.8" />
      <rect x="3.5" y="15.5" width="7" height="5" rx="1.8" />
    </>
  ),
  students: (
    <>
      <path d="m12 4 10 5-10 5L2 9z" />
      <path d="M6 11.2V16c0 1.4 2.7 3 6 3s6-1.6 6-3v-4.8" />
      <path d="M22 9v5.5" />
    </>
  ),
  guardians: (
    <>
      <circle cx="9" cy="8" r="3.5" />
      <path d="M2.5 20a6.5 6.5 0 0 1 13 0" />
      <path d="M16 4.8a3.5 3.5 0 0 1 0 6.4" />
      <path d="M18 14.4a6.5 6.5 0 0 1 3.5 5.6" />
    </>
  ),
  staff: (
    <>
      <rect x="3.5" y="6" width="17" height="14.5" rx="2.2" />
      <path d="M9.5 6V4.6c0-.6.5-1.1 1.1-1.1h2.8c.6 0 1.1.5 1.1 1.1V6" />
      <circle cx="12" cy="12" r="2" />
      <path d="M8.5 17.5a3.6 3.6 0 0 1 7 0" />
    </>
  ),
  displays: (
    <>
      <rect x="2.5" y="4" width="19" height="12.5" rx="2.2" />
      <path d="M8.5 20.5h7M12 16.5v4" />
    </>
  ),
  reports: (
    <>
      <path d="M4 3.5v15a2 2 0 0 0 2 2h14.5" />
      <path d="M8.5 16.5v-4M13 16.5v-9M17.5 16.5v-6" />
    </>
  ),
  settings: (
    <>
      <path d="M4 7h8M17 7h3M4 17h3M12 17h8" />
      <circle cx="14.5" cy="7" r="2.5" />
      <circle cx="9.5" cy="17" r="2.5" />
    </>
  ),
  setup: (
    <>
      <path d="m3.5 6.5 1.7 1.7L8.5 5M3.5 16l1.7 1.7 3.3-3.2" />
      <path d="M12.5 7h8M12.5 16.5h8" />
    </>
  ),
  audit: (
    <>
      <path d="M3.5 12a8.5 8.5 0 1 0 2.6-6.1L3.5 8.3" />
      <path d="M3.5 3.8v4.5H8M12 7.5V12l3.2 1.9" />
    </>
  ),
  subscription: (
    <>
      <rect x="2.5" y="5" width="19" height="14" rx="2.4" />
      <path d="M2.5 10h19M6.5 15h3.5" />
    </>
  ),
  schools: (
    <>
      <path d="M12 3v4M12 3h4v2.4h-4" />
      <path d="m5 11 7-4 7 4v9.5H5z" />
      <path d="M2.5 20.5h19M10 20.5V16h4v4.5M12 11.5h.01" />
    </>
  ),
  plans: (
    <>
      <path d="m12 3 9 4.7-9 4.7-9-4.7z" />
      <path d="m3 12.2 9 4.7 9-4.7M3 16.6l9 4.7 9-4.7" />
    </>
  ),
  flag: <path d="M5 21V4.2M5 4.5c4.5-2.6 8.5 2.6 14 0v10c-5.5 2.6-9.5-2.6-14 0" />,
  transfer: (
    <>
      <rect x="2.5" y="3.5" width="8" height="14" rx="1.8" />
      <rect x="13.5" y="6.5" width="8" height="14" rx="1.8" />
      <path d="M6 14.5h1M17 17.5h1" />
    </>
  ),
  support: (
    <>
      <path d="M4 15v-3a8 8 0 0 1 16 0v3" />
      <rect x="3" y="13.5" width="4" height="6" rx="1.5" />
      <rect x="17" y="13.5" width="4" height="6" rx="1.5" />
      <path d="M19 19.5c0 1.2-1.5 2-4 2h-2" />
    </>
  ),
  users: (
    <>
      <path d="M12 3 4.5 6v5.5c0 4.5 3.2 7.7 7.5 9.5 4.3-1.8 7.5-5 7.5-9.5V6z" />
      <circle cx="12" cy="10" r="2.2" />
      <path d="M8.5 16.2a3.7 3.7 0 0 1 7 0" />
    </>
  ),
  switch: <path d="M4 8.5h15M15.5 5 19 8.5 15.5 12M20 15.5H5M8.5 12 5 15.5 8.5 19" />,
  signOut: (
    <>
      <path d="M9.5 20.5H6a2 2 0 0 1-2-2v-13a2 2 0 0 1 2-2h3.5" />
      <path d="m15.5 16.5 4.5-4.5-4.5-4.5M20 12H9.5" />
    </>
  ),
} satisfies Record<string, ReactNode>;

export type IconName = keyof typeof ICONS;

export function Icon({ name, className = 'size-5' }: { name: IconName; className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.8"
      strokeLinecap="round"
      strokeLinejoin="round"
      className={`shrink-0 ${className}`}
      aria-hidden
    >
      {ICONS[name]}
    </svg>
  );
}
