<script setup lang="ts">
import { computed, onMounted, ref, shallowRef, watch } from 'vue';
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import type { AccountStatus, AdminUser, Page, Role } from '../api/types';
import { useServices } from '../app/services';
import FeedbackBlock from '../components/FeedbackBlock.vue';
import { useFeedback } from '../composables/useFeedback';
import { useLatestRequest } from '../composables/useLatestRequest';
import { useSession } from '../composables/useSession';
import { formatDateTime } from '../data/format';

const PAGE_SIZE = 50;
/** Nguon loi cua viec tai danh sach; loi cua thao tac tren tung dong khong mang nguon. */
const USERS_LIST = 'admin-users-list';

const { identity, clock } = useServices();
const { session } = useSession();
const feedback = useFeedback(clock);

const page = ref(1);
const roleFilter = ref<Role | ''>('');
const statusFilter = ref<AccountStatus | ''>('');
const rows = shallowRef<AdminUser[]>([]);
const total = ref(0);
const busy = ref(false);
const disabling = shallowRef<AdminUser | null>(null);
const reason = ref('');
const reasonError = ref<string | null>(null);

const { data, error: loadError, loading, run } = useLatestRequest((signal): Promise<Page<AdminUser>> =>
  identity.adminUsers({ page: page.value, pageSize: PAGE_SIZE, role: roleFilter.value || undefined, status: statusFilter.value || undefined }, signal),
);

const canGoBack = computed(() => page.value > 1);
const canGoForward = computed(() => page.value * PAGE_SIZE < total.value);

watch(data, value => {
  if (value !== null) {
    rows.value = value.items;
    total.value = value.total;
    feedback.resolve(USERS_LIST);
  }
});

watch(loadError, value => {
  if (value !== null) {
    feedback.report(value, USERS_LIST);
  }
});

onMounted(() => void run());

watch([roleFilter, statusFilter], () => {
  page.value = 1;
  void run();
});

function goTo(next: number): void {
  page.value = next;
  void run();
}

/** Chi la goi y o giao dien: nut bi tat, nhung server moi la ben quyet dinh (409 van duoc xu ly). */
function isLocked(user: AdminUser): boolean {
  return user.id === session.value?.user.id || user.role === 'admin';
}

function replaceRow(updated: AdminUser): void {
  rows.value = rows.value.map(row => (row.id === updated.id ? updated : row));
}

async function act(action: () => Promise<AdminUser>): Promise<boolean> {
  feedback.clear();
  busy.value = true;
  try {
    replaceRow(await action());
    return true;
  } catch (error) {
    if (error instanceof ApiError && error.code === 'user-not-found') {
      void run();
    } else if (error instanceof ApiError && error.code === 'invalid-reason') {
      reasonError.value = messageForProblem(error.code);
    } else {
      feedback.report(error);
    }

    return false;
  } finally {
    busy.value = false;
  }
}

function changeRole(user: AdminUser, event: Event): void {
  const role = (event.target as HTMLSelectElement).value as 'user' | 'developer';
  void act(() => identity.setUserRole(user.id, role));
}

function startDisable(user: AdminUser): void {
  disabling.value = user;
  reason.value = '';
  reasonError.value = null;
}

async function confirmDisable(): Promise<void> {
  const target = disabling.value;
  if (target === null) {
    return;
  }

  reasonError.value = null;
  const text = reason.value.trim();
  if (await act(() => identity.disableUser(target.id, text === '' ? undefined : text))) {
    disabling.value = null;
  }
}
</script>

<template>
  <h1>User administration</h1>
  <FeedbackBlock :problem="feedback.problem.value" :notice="feedback.notice.value" :remaining="feedback.remaining.value" />

  <div class="filters">
    <label>
      Role
      <select v-model="roleFilter">
        <option value="">All</option>
        <option value="user">User</option>
        <option value="developer">Developer</option>
        <option value="admin">Admin</option>
      </select>
    </label>
    <label>
      Status
      <select v-model="statusFilter">
        <option value="">All</option>
        <option value="active">Active</option>
        <option value="disabled">Disabled</option>
      </select>
    </label>
  </div>

  <p v-if="loading" class="muted" role="status">Loading…</p>

  <form v-if="disabling" class="panel disable-form" novalidate @submit.prevent="confirmDisable">
    <h2>Disable {{ disabling.email }}</h2>
    <label for="disable-reason">Reason (optional)</label>
    <input id="disable-reason" v-model="reason" type="text" autocomplete="off" :aria-invalid="reasonError ? 'true' : undefined" :aria-describedby="reasonError ? 'disable-reason-error' : undefined" />
    <p v-if="reasonError" id="disable-reason-error" class="field-error">{{ reasonError }}</p>
    <p class="row-actions">
      <button class="button" type="submit" :disabled="busy || feedback.blocked.value">Disable account</button>
      <button class="button button-quiet" type="button" @click="disabling = null">Cancel</button>
    </p>
  </form>

  <table v-if="rows.length > 0" class="users">
    <thead>
      <tr>
        <th scope="col">Email</th>
        <th scope="col">Name</th>
        <th scope="col">Role</th>
        <th scope="col">Status</th>
        <th scope="col">Created</th>
        <th scope="col"><span class="sr-only">Actions</span></th>
      </tr>
    </thead>
    <tbody>
      <tr v-for="user in rows" :key="user.id">
        <th scope="row">{{ user.email }}</th>
        <td>{{ user.displayName }}</td>
        <td>
          <span v-if="user.role === 'admin'">admin</span>
          <select v-else :value="user.role" :aria-label="`Role of ${user.email}`" :disabled="isLocked(user) || busy || feedback.blocked.value" @change="changeRole(user, $event)">
            <option value="user">user</option>
            <option value="developer">developer</option>
          </select>
        </td>
        <td>
          {{ user.status }}<template v-if="user.disabledReason"> ({{ user.disabledReason }})</template>
        </td>
        <td>{{ formatDateTime(user.createdAt) }}</td>
        <td>
          <span v-if="isLocked(user)" class="muted">Server only</span>
          <button v-else-if="user.status === 'active'" type="button" class="button button-quiet" :aria-label="`Disable ${user.email}`" :disabled="busy || feedback.blocked.value" @click="startDisable(user)">Disable</button>
          <button v-else type="button" class="button button-quiet" :aria-label="`Enable ${user.email}`" :disabled="busy || feedback.blocked.value" @click="act(() => identity.enableUser(user.id))">Enable</button>
        </td>
      </tr>
    </tbody>
  </table>
  <p v-else-if="!loading" class="muted">No users match.</p>

  <nav class="pager" aria-label="Pages">
    <button type="button" class="button button-quiet" :disabled="!canGoBack" @click="goTo(page - 1)">Previous</button>
    <span>Page {{ page }}, {{ total }} users</span>
    <button type="button" class="button button-quiet" :disabled="!canGoForward" @click="goTo(page + 1)">Next</button>
  </nav>
</template>

<style scoped>
.filters {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  margin-bottom: 12px;
}

select {
  min-height: 28px;
  font: inherit;
}

.users {
  width: 100%;
  font-size: 13px;
  background: var(--card);
  border-collapse: collapse;
}

.users th,
.users td {
  padding: 6px;
  text-align: left;
  border-bottom: 1px solid var(--line);
}

.disable-form {
  margin-bottom: 12px;
}

.disable-form label {
  display: block;
  margin-bottom: 4px;
  font-weight: 600;
}

.disable-form input {
  width: 100%;
  min-height: 36px;
  padding: 6px 10px;
  font: inherit;
  border: 1px solid var(--muted);
  border-radius: 6px;
}

.field-error {
  margin: 4px 0 0;
  color: var(--error);
}

.row-actions {
  display: flex;
  gap: 8px;
  margin: 10px 0 0;
}

.pager {
  display: flex;
  gap: 12px;
  align-items: center;
  margin-top: 12px;
}
</style>
