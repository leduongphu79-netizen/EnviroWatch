import { describe, expect, it } from 'vitest';
import { RateLimitBlocks } from '../../src/ratelimit/blocks';
import { FakeClock, FakeStorage } from '../fakes';

function build() {
  const clock = new FakeClock();
  const storage = new FakeStorage();
  return { clock, storage, blocks: new RateLimitBlocks(storage.tab(), clock) };
}

describe('RateLimitBlocks', () => {
  it('reports nothing before any block', () => {
    expect(build().blocks.remainingMs('account')).toBe(0);
  });

  it('blocks for the Retry-After seconds and then frees itself', async () => {
    const { clock, blocks } = build();

    blocks.block('account', 60);
    expect(blocks.remainingMs('account')).toBe(60_000);

    await clock.advance(59_999);
    expect(blocks.remainingMs('account')).toBe(1);

    await clock.advance(1);
    expect(blocks.remainingMs('account')).toBe(0);
  });

  it('defaults to 60 seconds when Retry-After is missing', () => {
    const { blocks } = build();

    blocks.block('data', undefined);

    expect(blocks.remainingMs('data')).toBe(60_000);
  });

  it('treats Retry-After: 0 as no block', () => {
    const { blocks } = build();

    blocks.block('data', 0);

    expect(blocks.remainingMs('data')).toBe(0);
  });

  it('keeps scopes separate', () => {
    const { blocks } = build();

    blocks.block('account', 60);

    expect(blocks.remainingMs('data')).toBe(0);
    expect(blocks.remainingMs('auth-strict')).toBe(0);
  });

  it('is shared with another tab', () => {
    const { clock, storage, blocks } = build();

    blocks.block('account', 30);

    expect(new RateLimitBlocks(storage.tab(), clock).remainingMs('account')).toBe(30_000);
  });

  it('does not shorten an existing longer block', () => {
    const { blocks } = build();

    blocks.block('account', 60);
    blocks.block('account', 5);

    expect(blocks.remainingMs('account')).toBe(60_000);
  });

  it('caps an absurd Retry-After at one hour, and really frees itself after that hour', async () => {
    const { clock, blocks } = build();

    blocks.block('account', 999_999);
    expect(blocks.remainingMs('account')).toBe(3_600_000);

    await clock.advance(3_600_000);
    expect(blocks.remainingMs('account')).toBe(0);
  });

  it('ignores a stored value further away than any block it could have written', () => {
    const { clock, storage } = build();
    storage.data.set('ew.blockedUntil.account', String(clock.now() + 3_600_001));

    expect(new RateLimitBlocks(storage.tab(), clock).remainingMs('account')).toBe(0);
  });

  it('accepts a stored value at exactly the one hour limit', () => {
    const { clock, storage } = build();
    storage.data.set('ew.blockedUntil.account', String(clock.now() + 3_600_000));

    expect(new RateLimitBlocks(storage.tab(), clock).remainingMs('account')).toBe(3_600_000);
  });

  it('ignores a corrupt stored value', () => {
    const { clock, storage } = build();
    storage.data.set('ew.blockedUntil.account', 'garbage');

    expect(new RateLimitBlocks(storage.tab(), clock).remainingMs('account')).toBe(0);
  });

  it('still works in this tab when storage is unavailable', () => {
    const clock = new FakeClock();
    const storage = new FakeStorage();
    storage.throwOnAccess = true;
    const blocks = new RateLimitBlocks(storage.tab(), clock);

    blocks.block('account', 60);

    expect(blocks.remainingMs('account')).toBe(60_000);
  });

  it('works with no storage at all', () => {
    const blocks = new RateLimitBlocks(null, new FakeClock());

    blocks.block('account', 60);

    expect(blocks.remainingMs('account')).toBe(60_000);
  });

  it('clearUserScopes clears per-user scopes but keeps per-IP ones', () => {
    const { blocks } = build();
    blocks.block('account', 60);
    blocks.block('data', 60);
    blocks.block('auth-strict', 60);
    blocks.block('auth-token', 60);

    blocks.clearUserScopes();

    expect(blocks.remainingMs('account')).toBe(0);
    expect(blocks.remainingMs('data')).toBe(0);
    expect(blocks.remainingMs('auth-strict')).toBe(60_000);
    expect(blocks.remainingMs('auth-token')).toBe(60_000);
  });

  it('clearAll clears everything', () => {
    const { blocks } = build();
    blocks.block('account', 60);
    blocks.block('auth-strict', 60);

    blocks.clearAll();

    expect(blocks.remainingMs('account')).toBe(0);
    expect(blocks.remainingMs('auth-strict')).toBe(0);
  });
});
