// @vitest-environment jsdom
import { effectScope } from 'vue';
import { describe, expect, it } from 'vitest';
import { ApiError } from '../../src/api/problem';
import { useFeedback } from '../../src/composables/useFeedback';
import { makeServices } from '../helpers/services';

const error = (code: string, status = 502) => new ApiError({ status, code });

function setup() {
  const t = makeServices(() => new Response(null));
  const scope = effectScope();
  const feedback = scope.run(() => useFeedback(t.services.clock))!;
  return { feedback };
}

describe('useFeedback sources', () => {
  it('a problem from a source goes when that source succeeds', () => {
    const { feedback } = setup();

    feedback.report(error('upstream-unavailable'), 'list');
    feedback.resolve('list');

    expect(feedback.problem.value).toBeNull();
  });

  it('a success elsewhere leaves it', () => {
    const { feedback } = setup();

    feedback.report(error('upstream-unavailable'), 'list');
    feedback.resolve('other');

    expect(feedback.problem.value?.code).toBe('upstream-unavailable');
  });

  it('a problem with no source is never resolved by a load', () => {
    const { feedback } = setup();

    feedback.report(error('upstream-timeout'));
    feedback.resolve('list');

    expect(feedback.problem.value?.code).toBe('upstream-timeout');
  });

  it('a new problem replaces the old and takes over its source', () => {
    const { feedback } = setup();
    feedback.report(error('upstream-unavailable'), 'list');

    feedback.report(error('upstream-timeout'), 'other');
    feedback.resolve('list');

    expect(feedback.problem.value?.code).toBe('upstream-timeout');
    feedback.resolve('other');
    expect(feedback.problem.value).toBeNull();
  });

  it('a problem that replaced a sourced one is not resolved by the old source', () => {
    const { feedback } = setup();
    feedback.report(error('upstream-unavailable'), 'list');

    feedback.report(error('upstream-timeout'));
    feedback.resolve('list');

    expect(feedback.problem.value?.code).toBe('upstream-timeout');
  });

  it('leaves a rate limit notice alone', () => {
    const { feedback } = setup();

    feedback.report(new ApiError({ status: 429, code: 'too-many-requests', retryAfter: 60 }), 'list');
    feedback.resolve('list');

    expect(feedback.notice.value).not.toBeNull();
    expect(feedback.blocked.value).toBe(true);
  });

  it('resolving twice is harmless and a resolved source does not hide a later problem', () => {
    const { feedback } = setup();
    feedback.report(error('upstream-unavailable'), 'list');
    feedback.resolve('list');
    feedback.resolve('list');

    feedback.report(error('upstream-timeout'));
    feedback.resolve('list');

    expect(feedback.problem.value?.code).toBe('upstream-timeout');
  });

  it('clear still removes everything', () => {
    const { feedback } = setup();
    feedback.report(error('upstream-unavailable'), 'list');

    feedback.clear();
    feedback.resolve('list');

    expect(feedback.problem.value).toBeNull();
  });
});
