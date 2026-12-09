import { isSignInLink, parseSignInLink, setCodeEntry } from '@/features/sign-in-code';

/** Takes the secret out of a sign-in link before the router sees it, so it never becomes a route. */
export function redirectSystemPath({ path }: { path: string; initial: boolean }): string {
  const code = parseSignInLink(path);
  if (code) return `/sign-in?n=${setCodeEntry(code).id}`;
  return isSignInLink(path) ? '/' : path;
}
