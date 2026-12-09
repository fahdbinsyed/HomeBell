import { describe, expect, it } from 'vitest';
import { DOTNET_FILE, renderDotnet } from '../src/i18n/dotnet';

describe('server text', () => {
  it('the generated C# matches the catalogs (run `pnpm --filter @homebell/copy update-server-text` to update)', async () => {
    await expect(renderDotnet()).toMatchFileSnapshot(`../${DOTNET_FILE}`);
  });
});
