<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from 'vue';
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import type { AlertRule, MetricInfo, Region, Severity, Subscription } from '../api/types';
import { useServices } from '../app/services';
import FeedbackBlock from '../components/FeedbackBlock.vue';
import { useFeedback } from '../composables/useFeedback';
import { describeRule, pruneSelection, selectableRules, toSubscriptionRequest } from './subscriptionForm';

const RULE_ERRORS = new Set(['invalid-rules', 'ineffective-subscription', 'invalid-severity']);

const { identity, catalog, clock } = useServices();
const feedback = useFeedback(clock);

const regions = shallowRef<Region[]>([]);
const rules = shallowRef<AlertRule[]>([]);
const metricInfo = shallowRef<MetricInfo[]>([]);
const subscriptions = shallowRef<Subscription[]>([]);
const loading = ref(true);

const region = ref('');
const minSeverity = ref<Severity>('warning');
const allRules = ref(true);
const selected = ref<string[]>([]);
const enabled = ref(true);
const regionError = ref<string | null>(null);
const rulesError = ref<string | null>(null);
const saved = ref(false);
const busy = ref(false);

const available = computed(() => new Set(selectableRules(rules.value, minSeverity.value).map(rule => rule.code)));
const canSubmit = computed(() => !busy.value && !feedback.blocked.value);

const abort = new AbortController();
onBeforeUnmount(() => abort.abort());

watch(minSeverity, value => {
  selected.value = pruneSelection(selected.value, rules.value, value);
});

async function reload(): Promise<void> {
  subscriptions.value = await identity.subscriptions(abort.signal);
}

onMounted(async () => {
  try {
    const [loadedRegions, loadedRules, metrics] = await Promise.all([catalog.regions(), catalog.alertRules(), catalog.metrics().catch(() => null)]);
    regions.value = loadedRegions;
    rules.value = loadedRules;
    metricInfo.value = metrics?.metrics ?? [];
    region.value = loadedRegions[0]?.slug ?? '';
    await reload();
  } catch (error) {
    if (!abort.signal.aborted) {
      feedback.report(error);
    }
  } finally {
    loading.value = false;
  }
});

function edit(subscription: Subscription): void {
  region.value = subscription.region.slug;
  minSeverity.value = subscription.minSeverity;
  allRules.value = subscription.rules === null;
  selected.value = subscription.rules?.map(rule => rule.code) ?? [];
  enabled.value = subscription.enabled;
  saved.value = false;
}

function clearMessages(): void {
  regionError.value = null;
  rulesError.value = null;
  saved.value = false;
  feedback.clear();
}

async function save(): Promise<void> {
  clearMessages();
  if (region.value === '') {
    regionError.value = 'Choose a region.';
    return;
  }

  if (!allRules.value && selected.value.length === 0) {
    rulesError.value = messageForProblem('invalid-rules');
    return;
  }

  busy.value = true;
  try {
    await identity.saveSubscription(region.value, toSubscriptionRequest({ minSeverity: minSeverity.value, allRules: allRules.value, selected: selected.value, enabled: enabled.value }));
    saved.value = true;
    await reload();
  } catch (error) {
    if (error instanceof ApiError && RULE_ERRORS.has(error.code)) {
      rulesError.value = messageForProblem(error.code);
    } else if (error instanceof ApiError && (error.code === 'invalid-region' || error.code === 'region-not-found')) {
      regionError.value = messageForProblem(error.code);
    } else {
      feedback.report(error);
    }
  } finally {
    busy.value = false;
  }
}

async function remove(subscription: Subscription): Promise<void> {
  clearMessages();
  busy.value = true;
  try {
    await identity.deleteSubscription(subscription.region.slug);
    await reload();
  } catch (error) {
    if (error instanceof ApiError && error.code === 'subscription-not-found') {
      await reload().catch(failure => feedback.report(failure));
    } else {
      feedback.report(error);
    }
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <h1>Alert subscriptions</h1>
  <p class="muted">You only receive notifications for alerts raised while you are subscribed. Earlier alerts are not sent afterwards.</p>
  <FeedbackBlock :problem="feedback.problem.value" :notice="feedback.notice.value" :remaining="feedback.remaining.value" />
  <p v-if="loading" class="muted" role="status">Loading…</p>

  <section class="panel" aria-labelledby="sub-form-heading">
    <h2 id="sub-form-heading">Subscribe to a region</h2>
    <form novalidate @submit.prevent="save">
      <div class="field">
        <label for="sub-region">Region</label>
        <select id="sub-region" v-model="region" :aria-invalid="regionError ? 'true' : undefined" :aria-describedby="regionError ? 'sub-region-error' : undefined">
          <option v-for="item in regions" :key="item.slug" :value="item.slug">{{ item.name }}, {{ item.country }}</option>
        </select>
        <p v-if="regionError" id="sub-region-error" class="field-error">{{ regionError }}</p>
      </div>

      <div class="field">
        <label for="sub-severity">Minimum severity</label>
        <select id="sub-severity" v-model="minSeverity">
          <option value="warning">Warning and critical</option>
          <option value="critical">Critical only</option>
        </select>
      </div>

      <fieldset :aria-describedby="rulesError ? 'sub-rules-error' : undefined">
        <legend>Alert rules</legend>
        <label class="check"><input v-model="allRules" type="checkbox" /> All rules</label>
        <template v-if="!allRules">
          <label v-for="rule in rules" :key="rule.code" class="check">
            <input v-model="selected" type="checkbox" :value="rule.code" :disabled="!available.has(rule.code)" />
            {{ describeRule(rule, metricInfo) }} <span class="muted">({{ rule.severity }})</span>
          </label>
        </template>
        <p v-if="rulesError" id="sub-rules-error" class="field-error" role="alert">{{ rulesError }}</p>
      </fieldset>

      <label class="check"><input v-model="enabled" type="checkbox" /> Active (untick to pause)</label>

      <button class="button" type="submit" :disabled="!canSubmit">Save</button>
      <p v-if="saved" class="saved" role="status">Saved. Changes take effect within a few seconds.</p>
    </form>
  </section>

  <section aria-labelledby="sub-list-heading">
    <h2 id="sub-list-heading">Your subscriptions</h2>
    <p v-if="!loading && subscriptions.length === 0" class="muted">You have no subscriptions yet.</p>
    <table v-if="subscriptions.length > 0" class="list">
      <thead>
        <tr>
          <th scope="col">Region</th>
          <th scope="col">Minimum</th>
          <th scope="col">Rules</th>
          <th scope="col">Status</th>
          <th scope="col"><span class="sr-only">Actions</span></th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="item in subscriptions" :key="item.region.slug">
          <th scope="row">{{ item.region.name }}</th>
          <td>{{ item.minSeverity }}</td>
          <td>{{ item.rules === null ? 'All rules' : item.rules.map(rule => rule.name).join(', ') }}</td>
          <td>{{ item.enabled ? 'Active' : 'Paused' }}</td>
          <td class="actions">
            <button type="button" class="button button-quiet" :aria-label="`Edit ${item.region.name}`" @click="edit(item)">Edit</button>
            <button type="button" class="button button-quiet" :aria-label="`Remove ${item.region.name}`" :disabled="!canSubmit" @click="remove(item)">Remove</button>
          </td>
        </tr>
      </tbody>
    </table>
  </section>
</template>

<style scoped>
.field {
  margin-bottom: 12px;
}

.field label {
  display: block;
  margin-bottom: 4px;
  font-weight: 600;
}

select {
  min-height: 36px;
  font: inherit;
}

fieldset {
  margin: 0 0 12px;
  border: 1px solid var(--line);
  border-radius: 6px;
}

legend {
  font-weight: 600;
}

.check {
  display: block;
  margin: 4px 0;
}

.field-error {
  margin: 4px 0 0;
  color: var(--error);
}

.saved {
  margin: 8px 0 0;
}

.list {
  width: 100%;
  font-size: 13px;
  background: var(--card);
  border-collapse: collapse;
}

.list th,
.list td {
  padding: 6px;
  text-align: left;
  border-bottom: 1px solid var(--line);
}

.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
</style>
