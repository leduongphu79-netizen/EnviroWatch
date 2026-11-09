import type { ApiClient } from './client';
import type { MarkAllReadResponse, NotificationItem, NotificationPage, UnreadCount } from './types';

export interface ListOptions {
  limit: number;
  unreadOnly: boolean;
  /** Chuoi mo lay nguyen tu `nextCursor`. */
  cursor?: string | null;
}

const required = { auth: 'required', scope: 'account' } as const;
const signalOf = (signal?: AbortSignal) => (signal ? { signal } : {});

export class NotificationsApi {
  constructor(private readonly client: ApiClient) {}

  /** R22. */
  list(options: ListOptions, signal?: AbortSignal): Promise<NotificationPage> {
    const query = new URLSearchParams({ limit: String(options.limit) });
    if (options.unreadOnly) {
      query.set('unread', 'true');
    }

    if (options.cursor) {
      query.set('cursor', options.cursor);
    }

    return this.client.request(`/api/notifications?${query.toString()}`, { ...required, ...signalOf(signal) });
  }

  /** R23. */
  unreadCount(signal?: AbortSignal): Promise<UnreadCount> {
    return this.client.request('/api/notifications/unread-count', { ...required, ...signalOf(signal) });
  }

  /** R24. */
  markRead(id: string): Promise<NotificationItem> {
    return this.client.request(`/api/notifications/${encodeURIComponent(id)}/read`, { ...required, method: 'POST' });
  }

  /** R25. */
  markAllRead(upTo: string): Promise<MarkAllReadResponse> {
    return this.client.request('/api/notifications/read-all', { ...required, method: 'POST', body: { upTo } });
  }
}
