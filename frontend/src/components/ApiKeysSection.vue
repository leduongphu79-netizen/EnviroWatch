<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, shallowRef } from 'vue';
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import type { ApiKeyInfo, CreatedApiKey } from '../api/types';
import { useServices } from '../app/services';
import { useFeedback } from '../composables/useFeedback';
import { formatDateTime } from '../data/format';
import FeedbackBlock from './FeedbackBlock.vue';
import FormField from './FormField.vue';

const { identity, clock } = useServices();
const feedback = useFeedback(clock);

const keys = shallowRef<ApiKeyInfo[]>([]);
const name = ref('');
const nameError = ref<string | undefined>();
const busy = ref(false);
const copied = ref(false);
/** Khoa day du CHI song trong bien nay: khong vao storage, URL hay log, va bi xoa khi roi trang. */
const created = shallowRef<CreatedApiKey | null>(null);

const abort = new AbortController();

async function reload(): Promise<void> {
  keys.value = await identity.apiKeys(abort.signal);
}

onMounted(() => {
  reload().catch(error => {
    if (!abort.signal.aborted) {
      feedback.report(error);
    }
  });
});

onBeforeUnmount(() => {
  abort.abort();
  created.value = null;
});

async function create(): Promise<void> {
  nameError.value = undefined;
  feedback.clear();
  created.value = null;
  copied.value = false;
  if (name.value.trim() === '') {
    nameError.value = 'Enter a key name.';
    return;
  }

  busy.value = true;
  try {
    created.value = await identity.createApiKey(name.value);
    name.value = '';
    await reload();
  } catch (error) {
    if (error instanceof ApiError && error.code === 'invalid-api-key-name') {
      nameError.value = messageForProblem(error.code);
    } else {
      feedback.report(error);
    }
  } finally {
    busy.value = false;
  }
}

async function copy(): Promise<void> {
  if (created.value !== null) {
    await navigator.clipboard.writeText(created.value.key);
    copied.value = true;
  }
}

function dismiss(): void {
  created.value = null;
  copied.value = false;
}

async function revoke(key: ApiKeyInfo): Promise<void> {
  if (!window.confirm(`Revoke the API key "${key.name}"? This cannot be undone.`)) {
    return;
  }

  feedback.clear();
  busy.value = true;
  try {
    await identity.revokeApiKey(key.id);
    await reload();
  } catch (error) {
    if (error instanceof ApiError && error.code === 'api-key-not-found') {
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
  <section class="panel" aria-labelledby="keys-heading">
    <h2 id="keys-heading">API keys</h2>
    <FeedbackBlock :problem="feedback.problem.value" :notice="feedback.notice.value" :remaining="feedback.remaining.value" />

    <div v-if="created" class="new-key" role="status">
      <p><strong>Copy this key now. It will not be shown again.</strong></p>
      <code>{{ created.key }}</code>
      <p class="key-actions">
        <button type="button" class="button button-quiet" @click="copy">{{ copied ? 'Copied' : 'Copy' }}</button>
        <button type="button" class="button button-quiet" @click="dismiss">Done</button>
      </p>
    </div>

    <form novalidate @submit.prevent="create">
      <FormField id="key-name" v-model="name" label="Key name" type="text" autocomplete="off" :error="nameError" />
      <button class="button" type="submit" :disabled="busy || feedback.blocked.value">Create key</button>
    </form>

    <table v-if="keys.length > 0" class="keys">
      <thead>
        <tr>
          <th scope="col">Name</th>
          <th scope="col">Prefix</th>
          <th scope="col">Created</th>
          <th scope="col">Status</th>
          <th scope="col"><span class="sr-only">Actions</span></th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="key in keys" :key="key.id">
          <th scope="row">{{ key.name }}</th>
          <td><code>{{ key.prefix }}</code></td>
          <td>{{ formatDateTime(key.createdAt) }}</td>
          <td>{{ key.revokedAt === null ? 'Active' : 'Revoked' }}</td>
          <td>
            <button v-if="key.revokedAt === null" type="button" class="button button-quiet" :aria-label="`Revoke ${key.name}`" :disabled="busy || feedback.blocked.value" @click="revoke(key)">Revoke</button>
          </td>
        </tr>
      </tbody>
    </table>
  </section>
</template>

<style scoped>
.panel {
  margin-bottom: 14px;
}

.new-key {
  margin-bottom: 12px;
  padding: 10px;
  overflow-wrap: anywhere;
  background: var(--warn-bg);
  border-radius: 6px;
}

.new-key p {
  margin: 0 0 6px;
}

.key-actions {
  display: flex;
  gap: 8px;
  margin-top: 8px;
}

.keys {
  width: 100%;
  margin-top: 12px;
  font-size: 13px;
  border-collapse: collapse;
}

.keys th,
.keys td {
  padding: 6px;
  text-align: left;
  border-bottom: 1px solid var(--line);
}
</style>
