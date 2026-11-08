import { describe, expect, it } from 'vitest';
import { safeRedirect } from '../../src/auth/redirect';

describe('safeRedirect', () => {
  it.each([
    ['/', '/'],
    ['/subscriptions', '/subscriptions'],
    ['/regions/hanoi', '/regions/hanoi'],
    ['/regions/hanoi?metric=aqi&hours=24', '/regions/hanoi?metric=aqi&hours=24'],
    ['/account#api-keys', '/account#api-keys'],
    ['/loginfoo', '/loginfoo'],
    ['/login/extra', '/login/extra'],
    ['/regions/hanoi?note=a%2Fb', '/regions/hanoi?note=a%2Fb'],
  ])('accepts %s', (raw, expected) => {
    expect(safeRedirect(raw)).toBe(expected);
  });

  it.each([
    [null],
    [undefined],
    [''],
    ['subscriptions'],
    ['https://evil.example/'],
    ['http://evil.example'],
    ['javascript:alert(1)'],
    ['//evil.example'],
    ['///evil.example'],
    ['/\\evil.example'],
    ['\\\\evil.example'],
    ['/\t/evil.example'],
    ['/\n/evil.example'],
    ['/\u0000x'],
    ['//envirowatch.invalid/x'],
    ['/.//evil'],
    ['///evil'],
    ['/\\evil'],
    ['/\t/evil'],
    ['/\r/evil'],
    ['/\u0001evil'],
    ['/\u001fevil'],
    ['/\u007fevil'],
    ['/%2f/evil'],
    ['/%2F/evil'],
    ['/%5cevil'],
    ['/%5Cevil'],
    ['/%2e%2e//evil'],
    ['/.//evil.example'],
    ['/a/..//evil.example'],
    ['/a/../..//evil.example'],
  ])('rejects the open-redirect shape %j', raw => {
    expect(safeRedirect(raw)).toBeNull();
  });

  it.each([
    ['/login'],
    ['/register'],
    ['/login/'],
    ['/register/'],
    ['/LOGIN'],
    ['/Register'],
    ['/login?redirect=/x'],
    ['/login#frag'],
    ['/./login'],
    ['/x/../login'],
    ['/%2e%2e/login'],
    ['/x/%2e%2e/register'],
    ['/%6Cogin'.replace('%6C', 'l')],
  ])('rejects the auth page %s, which would loop after sign-in', raw => {
    expect(safeRedirect(raw)).toBeNull();
  });

  it('never returns a value that the browser would treat as another origin', () => {
    for (const raw of ['/a', '/a/..//evil.example', '/.//evil.example', '/a/b/../..//evil.example', '/%2F/evil.example']) {
      const result = safeRedirect(raw);
      if (result !== null) {
        expect(new URL(result, 'http://app.invalid').origin).toBe('http://app.invalid');
      }
    }
  });
});
