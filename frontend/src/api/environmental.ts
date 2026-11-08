import type { ApiClient, RequestOptions } from './client';
import type { CurrentResponse, FiresResponse, HistoryResponse, MapEntry, MetricsResponse, Region } from './types';

export class EnvironmentalApi {
  constructor(private readonly client: ApiClient) {}

  private get<T>(path: string, signal: AbortSignal | undefined): Promise<T> {
    const options: RequestOptions = { auth: 'optional', scope: 'data', ...(signal ? { signal } : {}) };
    return this.client.request<T>(`/api/environmental${path}`, options);
  }

  /** R1. */
  regions(signal?: AbortSignal): Promise<Region[]> {
    return this.get('/regions', signal);
  }

  /** R2. */
  metrics(signal?: AbortSignal): Promise<MetricsResponse> {
    return this.get('/metrics', signal);
  }

  /** R3. */
  current(slug: string, signal?: AbortSignal): Promise<CurrentResponse> {
    return this.get(`/regions/${encodeURIComponent(slug)}/current`, signal);
  }

  /** R4. */
  history(slug: string, metric: string, hours: number, signal?: AbortSignal): Promise<HistoryResponse> {
    const query = new URLSearchParams({ metric, hours: String(hours) });
    return this.get(`/regions/${encodeURIComponent(slug)}/history?${query.toString()}`, signal);
  }

  /** R5. */
  map(signal?: AbortSignal): Promise<MapEntry[]> {
    return this.get('/map', signal);
  }

  /** R6. */
  fires(signal?: AbortSignal): Promise<FiresResponse> {
    return this.get('/fires', signal);
  }
}
