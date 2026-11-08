// R1, R2, R11 gan nhu khong doi: moi phien trang chi tai mot lan (frontend-design §3.7).
import type { EnvironmentalApi } from '../api/environmental';
import type { IdentityApi } from '../api/identity';
import type { AlertRule, MetricsResponse, Region } from '../api/types';

export class Catalog {
  private readonly cache = new Map<string, Promise<unknown>>();

  constructor(
    private readonly environmental: EnvironmentalApi,
    private readonly identity: IdentityApi,
  ) {}

  regions(): Promise<Region[]> {
    return this.once('regions', () => this.environmental.regions());
  }

  metrics(): Promise<MetricsResponse> {
    return this.once('metrics', () => this.environmental.metrics());
  }

  alertRules(): Promise<AlertRule[]> {
    return this.once('alert-rules', () => this.identity.alertRules());
  }

  private once<T>(key: string, load: () => Promise<T>): Promise<T> {
    const cached = this.cache.get(key);
    if (cached !== undefined) {
      return cached as Promise<T>;
    }

    const pending = load();
    this.cache.set(key, pending);
    // Khong giu lai loi: lan goi sau phai duoc thu lai.
    pending.catch(() => this.cache.delete(key));
    return pending;
  }
}
