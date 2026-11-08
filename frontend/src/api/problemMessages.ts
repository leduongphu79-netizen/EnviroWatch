// Ma loi -> cau cho nguoi dung. Re nhanh theo ma, khong theo `detail` cua server (hai nguon co the viet khac nhau).
// Doi chieu voi Phu luc A cua handoff va voi ma C# trong tests/unit/problem.test.ts.

/** Ma do client tu sinh, khong bao gio den tu server. */
export const CLIENT_ONLY_CODES = ['network-error', 'unknown'] as const;

export const problemMessages = {
  // Gateway
  'not-found': 'That page or action does not exist.',
  unauthorized: 'Please sign in to continue.',
  forbidden: 'Your account does not have permission to do this.',
  'too-many-requests': 'Too many requests. Please wait before trying again.',
  'ambiguous-credentials': 'The request carried conflicting credentials.',
  'invalid-credential-headers': 'The request carried invalid credentials.',
  'credential-not-accepted': 'This kind of credential is not accepted here.',
  'invalid-api-key': 'The API key is invalid or has been revoked.',
  'payload-too-large': 'That is too much data to send at once.',
  'invalid-request': 'The request could not be understood.',
  'upstream-unavailable': 'The service is not reachable right now. Please try again shortly.',
  'upstream-timeout': 'The service took too long to respond. Please try again.',
  'service-unavailable': 'This feature is temporarily unavailable. Please try again shortly.',

  // Identity
  'invalid-body': 'Some of the submitted information is missing or malformed.',
  'invalid-email': 'Enter a valid email address, such as name@example.com.',
  'invalid-password':
    'Use 15 to 128 characters. Avoid common or repetitive passwords and do not use your email address.',
  'invalid-display-name': 'Enter a display name of 1 to 100 characters, without control characters.',
  'email-taken': 'An account with this email address already exists.',
  'invalid-credentials': 'Email or password is incorrect.',
  'account-disabled': 'This account has been disabled by an administrator.',
  'too-many-attempts': 'Too many attempts. Please wait before trying again.',
  'invalid-refresh-token': 'Your session has ended. Please sign in again.',
  'invalid-current-password': 'Your current password is incorrect.',
  'invalid-region': 'That region identifier is not valid.',
  'region-not-found': 'That region is not monitored.',
  'invalid-severity': 'Choose either warning or critical.',
  'invalid-rules': 'Choose at least one valid rule, or all rules.',
  'ineffective-subscription': 'None of the selected rules reaches the chosen minimum severity.',
  'subscription-limit-reached': 'You have reached the limit of 10 regions. Remove one first.',
  'subscription-not-found': 'You are not subscribed to this region.',
  'user-not-found': 'That account no longer exists.',
  'cannot-modify-self': 'You cannot disable or change the role of your own account.',
  'cannot-modify-admin': 'Administrator accounts can only be changed from the server command line.',
  'invalid-reason': 'The reason must be at most 200 characters, without control characters.',
  'invalid-query': 'The list filters are not valid.',
  'invalid-role': 'Choose either user or developer.',
  'invalid-api-key-name': 'Enter a key name of 1 to 100 characters, without control characters.',
  'api-key-limit-reached': 'You have reached the limit of 5 active API keys. Revoke one first.',
  'api-key-not-found': 'That API key no longer exists.',
  internal: 'Something went wrong on our side. Please try again.',

  // Environmental
  'invalid-metric': 'That measurement is not available.',
  'invalid-hours': 'Choose a time range from 1 to 720 hours.',

  // Notifications
  'notification-not-found': 'That notification is no longer available.',
  'invalid-limit': 'The page size is not valid.',
  'invalid-cursor': 'The list position has expired. Reload the list.',
  'invalid-unread': 'The unread filter is not valid.',

  // Chi client
  'network-error': 'Could not reach the server. Check your connection and try again.',
  unknown: 'Something went wrong. Please try again.',
} as const satisfies Record<string, string>;

export type ProblemCode = keyof typeof problemMessages;

export function isKnownProblemCode(code: string): code is ProblemCode {
  return Object.hasOwn(problemMessages, code);
}

export function messageForProblem(code: string): string {
  return isKnownProblemCode(code) ? problemMessages[code] : problemMessages.unknown;
}
