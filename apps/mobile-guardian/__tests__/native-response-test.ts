/**
 * Regression: expo/fetch (the global fetch in the app) returns its own FetchResponse, which is not an
 * instance of the global Response. openapi-fetch rejects such an object when a middleware returns it,
 * so every real request failed as "Can't reach HomeBell". Mock mode uses real Response objects.
 */
import { ApiError, createGuardianClient, unwrap } from '@homebell/api-client';

const nativeResponse = (status: number, body: unknown) => {
  const text = JSON.stringify(body);
  const r = {
    status,
    ok: status >= 200 && status < 300,
    headers: new Headers({ 'content-type': 'application/json' }),
    text: async () => text,
    json: async () => JSON.parse(text),
    clone: () => r,
  };
  return r as unknown as Response;
};

const clientReturning = (response: Response, onUnauthorized?: () => void) =>
  createGuardianClient({
    baseUrl: 'https://api.homebell.app',
    fetch: async () => response,
    getDeviceId: () => '7b0e2f7c-1111-4222-8333-444455556666',
    onUnauthorized,
  });

it('accepts a response object that is not an instance of Response', async () => {
  const challenge = { challengeId: 'c1', maskedPhone: '+1 ••• 0001' };
  const client = clientReturning(nativeResponse(202, challenge));
  const sent = await unwrap(
    client.POST('/v1/auth/otp/send', { body: { phone: '+966500000001', purpose: 'login' } }),
  );
  expect(sent).toEqual(challenge);
});

it('still reports a 401 and raises the API error', async () => {
  const onUnauthorized = jest.fn();
  const client = clientReturning(nativeResponse(401, {}), onUnauthorized);
  await expect(unwrap(client.GET('/v1/me/profile'))).rejects.toBeInstanceOf(ApiError);
  expect(onUnauthorized).toHaveBeenCalledTimes(1);
});
