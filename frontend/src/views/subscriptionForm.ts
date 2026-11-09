// Logic form dang ky nhan canh bao (frontend-design §4.1).
import type { AlertRule, MetricInfo, Severity, SubscriptionRequest } from '../api/types';

const RANK: Record<Severity, number> = { warning: 1, critical: 2 };

/** Luat co the kich hoat voi muc toi thieu da chon. Lay tu R11, khong cung hoa. */
export function selectableRules(rules: readonly AlertRule[], minSeverity: Severity): AlertRule[] {
  return rules.filter(rule => RANK[rule.severity] >= RANK[minSeverity]);
}

export function pruneSelection(selected: readonly string[], rules: readonly AlertRule[], minSeverity: Severity): string[] {
  const allowed = new Set(selectableRules(rules, minSeverity).map(rule => rule.code));
  return selected.filter(code => allowed.has(code));
}

const COMPARATORS: Readonly<Record<string, string>> = { '>=': '≥', '<=': '≤' };

export function describeRule(rule: AlertRule, metrics: readonly MetricInfo[]): string {
  const conditions = rule.conditions.map(condition => {
    const info = metrics.find(metric => metric.metric === condition.metric);
    const name = info?.short ?? condition.metric;
    const unit = info && info.unit !== '' ? ` ${info.unit}` : '';
    return `${name} ${COMPARATORS[condition.comparator] ?? condition.comparator} ${condition.threshold}${unit}`;
  });
  return `${rule.name} (${conditions.join(' and ')})`;
}

export interface SubscriptionFormValue {
  minSeverity: Severity;
  allRules: boolean;
  selected: readonly string[];
  enabled: boolean;
}

export function toSubscriptionRequest(form: SubscriptionFormValue): SubscriptionRequest {
  return { minSeverity: form.minSeverity, rules: form.allRules ? null : [...form.selected], enabled: form.enabled };
}
