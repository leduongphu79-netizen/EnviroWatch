import { describe, expect, it } from 'vitest';
import handoff from '../../../docs/frontend-handoff.md?raw';
import gatewayProblems from '../../../src/Gateway/EnviroWatch.Gateway/Hosting/GatewayProblems.cs?raw';
import environmentalProblems from '../../../src/Services/Environmental/EnviroWatch.Environmental.Api/Hosting/ProblemResults.cs?raw';
import identityProblems from '../../../src/Services/Identity/EnviroWatch.Identity.Api/Hosting/ProblemResults.cs?raw';
import notificationProblems from '../../../src/Services/Notification/EnviroWatch.Notification.Worker/Hosting/ProblemResults.cs?raw';
import { ApiError, parseRetryAfter, problemCodeFromType, problemFromResponse } from '../../src/api/problem';
import { CLIENT_ONLY_CODES, messageForProblem, problemMessages } from '../../src/api/problemMessages';
import { problems } from '../fixtures/handoff';

function response(body: unknown, status: number, headers: Record<string, string> = {}): Response {
  return new Response(typeof body === 'string' ? body : JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/problem+json', ...headers },
  });
}

function appendixACodes(): string[] {
  const start = handoff.indexOf('## Phụ lục A');
  const end = handoff.indexOf('## Phụ lục B');
  expect(start).toBeGreaterThan(0);
  expect(end).toBeGreaterThan(start);

  const codes = new Set<string>();
  for (const line of handoff.slice(start, end).split(/\r?\n/)) {
    if (!line.startsWith('| `')) {
      continue;
    }

    const firstCell = line.split('|')[1] ?? '';
    for (const match of firstCell.matchAll(/`([a-z-]+)`/g)) {
      codes.add(match[1]!);
    }
  }

  return [...codes].sort();
}

function codesInCSharp(source: string): string[] {
  return [...source.matchAll(/\(?\b(?:ctx, )?(\d{3}), "([a-z-]+)", "/g)].map(m => m[2]!);
}

describe('problemFromResponse', () => {
  it('reads every field from a real Gateway body and its headers', async () => {
    const error = await problemFromResponse(
      response(problems.tooManyRequests, 429, { 'Retry-After': '60', 'X-Request-Id': 'eca5bf84b49e4e7db12097e1a13805ad' }),
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(429);
    expect(error.code).toBe('too-many-requests');
    expect(error.detail).toContain('Retry-After');
    expect(error.traceId).toBe('eca5bf84b49e4e7db12097e1a13805ad');
    expect(error.requestId).toBe('eca5bf84b49e4e7db12097e1a13805ad');
    expect(error.retryAfter).toBe(60);
  });

  it('keeps the service traceId and the Gateway request id apart', async () => {
    const error = await problemFromResponse(response(problems.notificationNotFound, 404, { 'X-Request-Id': 'gateway-id' }));

    expect(error.traceId).toBe('0HNPTMSAR7UHN:00000008');
    expect(error.requestId).toBe('gateway-id');
  });

  it.each(Object.entries(problems))('maps the real %s body to its code and a known message', async (_name, body) => {
    const error = await problemFromResponse(response(body, body.status));

    expect(error.status).toBe(body.status);
    expect(body.type.endsWith(`/problems/${error.code}`)).toBe(true);
    expect(Object.hasOwn(problemMessages, error.code)).toBe(true);
  });

  it('treats the two different unauthorized details as the same code', async () => {
    const gateway = await problemFromResponse(response(problems.gatewayUnauthorized, 401));
    const identity = await problemFromResponse(response(problems.identityUnauthorized, 401));

    expect(gateway.detail).not.toBe(identity.detail);
    expect(gateway.code).toBe(identity.code);
  });

  it.each([
    ['an empty body', ''],
    ['an HTML error page', '<html>Bad gateway</html>'],
    ['a JSON array', '[]'],
    ['JSON null', 'null'],
    ['a body without type', '{"title":"x"}'],
    ['a non-string type', '{"type":42}'],
  ])('survives %s and still reports the status', async (_name, body) => {
    const error = await problemFromResponse(response(body, 502));

    expect(error.status).toBe(502);
    expect(error.code).toBe('unknown');
    expect(error.traceId).toBeUndefined();
  });

  it('ignores non-string detail and traceId', async () => {
    const error = await problemFromResponse(response({ type: 'x/problems/forbidden', detail: 1, traceId: {} }, 403));

    expect(error.code).toBe('forbidden');
    expect(error.detail).toBe('');
    expect(error.traceId).toBeUndefined();
  });
});

describe('parseRetryAfter', () => {
  it.each([
    ['60', 60],
    [' 5 ', 5],
    ['0', 0],
  ])('reads %j as seconds', (value, expected) => {
    expect(parseRetryAfter(value)).toBe(expected);
  });

  it.each([[null], [''], ['soon'], ['-1'], ['1.5'], ['Wed, 21 Oct 2026 07:28:00 GMT']])('treats %j as absent', value => {
    expect(parseRetryAfter(value)).toBeUndefined();
  });
});

describe('problemCodeFromType', () => {
  it('takes the segment after /problems/', () => {
    expect(problemCodeFromType('https://envirowatch.local/problems/email-taken')).toBe('email-taken');
  });

  it.each([[undefined], [null], [7], ['https://example.org/other'], ['https://envirowatch.local/problems/']])('falls back to unknown for %j', type => {
    expect(problemCodeFromType(type)).toBe('unknown');
  });
});

describe('problemMessages coverage', () => {
  const serverCodes = Object.keys(problemMessages)
    .filter(code => !(CLIENT_ONLY_CODES as readonly string[]).includes(code))
    .sort();

  it('parses a plausible Appendix A', () => {
    expect(appendixACodes().length).toBeGreaterThan(40);
  });

  it('has a message for every code of handoff Appendix A, and no stale extras', () => {
    expect(serverCodes).toEqual(appendixACodes());
  });

  it.each([
    ['Gateway', gatewayProblems, 13],
    ['Identity', identityProblems, 29],
    ['Environmental', environmentalProblems, 4],
    ['Notification', notificationProblems, 7],
  ])('has a message for every code the %s C# source can emit', (_service, source, count) => {
    const codes = codesInCSharp(source);

    expect(new Set(codes).size).toBe(count);
    for (const code of codes) {
      expect(serverCodes).toContain(code);
    }
  });

  it('never leaves a message blank', () => {
    for (const message of Object.values(problemMessages)) {
      expect(message.trim()).not.toBe('');
    }
  });

  it('falls back to the generic message for an unrecognised code', () => {
    expect(messageForProblem('brand-new-code')).toBe(problemMessages.unknown);
    expect(messageForProblem('toString')).toBe(problemMessages.unknown);
    expect(messageForProblem('email-taken')).toBe(problemMessages['email-taken']);
  });
});
