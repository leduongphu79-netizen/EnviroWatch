<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, shallowRef } from 'vue';
import { useRouter } from 'vue-router';
import { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import type { Profile } from '../api/types';
import { useServices } from '../app/services';
import ApiKeysSection from '../components/ApiKeysSection.vue';
import FeedbackBlock from '../components/FeedbackBlock.vue';
import FormField from '../components/FormField.vue';
import { useFeedback } from '../composables/useFeedback';
import { formatDateTime } from '../data/format';
import { passwordTooShort } from './authForm';

const { identity, store, coordinator, clock } = useServices();
const router = useRouter();
const profileFeedback = useFeedback(clock);
const passwordFeedback = useFeedback(clock);

const profile = shallowRef<Profile | null>(store.read()?.user ?? null);
const displayName = ref(profile.value?.displayName ?? '');
const nameError = ref<string | undefined>();
const nameSaved = ref(false);
const savingName = ref(false);

const currentPassword = ref('');
const newPassword = ref('');
const passwordErrors = reactive<{ current?: string | undefined; next?: string | undefined }>({});
const changingPassword = ref(false);

const showApiKeys = computed(() => profile.value?.role === 'developer' || profile.value?.role === 'admin');

const abort = new AbortController();
onBeforeUnmount(() => abort.abort());

onMounted(async () => {
  try {
    const loaded = await identity.me(abort.signal);
    profile.value = loaded;
    displayName.value = loaded.displayName;
  } catch (error) {
    if (!abort.signal.aborted) {
      profileFeedback.report(error);
    }
  }
});

async function saveName(): Promise<void> {
  nameError.value = undefined;
  nameSaved.value = false;
  profileFeedback.clear();
  if (displayName.value.trim() === '') {
    nameError.value = 'Enter a display name.';
    return;
  }

  savingName.value = true;
  try {
    const updated = await identity.updateDisplayName(displayName.value);
    profile.value = updated;
    nameSaved.value = true;
    const session = store.read();
    if (session !== null) {
      store.write({ ...session, user: updated });
    }
  } catch (error) {
    if (error instanceof ApiError && error.code === 'invalid-display-name') {
      nameError.value = messageForProblem(error.code);
    } else {
      profileFeedback.report(error);
    }
  } finally {
    savingName.value = false;
  }
}

async function changePassword(): Promise<void> {
  passwordErrors.current = currentPassword.value === '' ? 'Enter your current password.' : undefined;
  passwordErrors.next = passwordTooShort(newPassword.value) ? messageForProblem('invalid-password') : undefined;
  passwordFeedback.clear();
  if (passwordErrors.current !== undefined || passwordErrors.next !== undefined) {
    return;
  }

  changingPassword.value = true;
  try {
    await identity.changePassword({ currentPassword: currentPassword.value, newPassword: newPassword.value });
    // Server da thu hoi moi token cua nguoi nay: phien o day khong con dung duoc.
    store.clear();
    await router.replace({ name: 'login', state: { passwordChanged: true } });
  } catch (error) {
    if (error instanceof ApiError && error.code === 'invalid-current-password') {
      passwordErrors.current = messageForProblem(error.code);
    } else if (error instanceof ApiError && error.code === 'invalid-password') {
      passwordErrors.next = messageForProblem(error.code);
    } else {
      passwordFeedback.report(error);
    }
  } finally {
    changingPassword.value = false;
  }
}

async function signOut(): Promise<void> {
  await coordinator.logout();
  await router.replace({ name: 'login' });
}
</script>

<template>
  <h1>Account</h1>

  <section class="panel" aria-labelledby="profile-heading">
    <h2 id="profile-heading">Profile</h2>
    <FeedbackBlock :problem="profileFeedback.problem.value" :notice="profileFeedback.notice.value" :remaining="profileFeedback.remaining.value" />
    <dl v-if="profile">
      <dt>Email</dt>
      <dd>{{ profile.email }}</dd>
      <dt>Role</dt>
      <dd>{{ profile.role }}</dd>
      <dt>Member since</dt>
      <dd>{{ formatDateTime(profile.createdAt) }}</dd>
    </dl>
    <form novalidate @submit.prevent="saveName">
      <FormField id="account-name" v-model="displayName" label="Display name" type="text" autocomplete="nickname" :error="nameError" />
      <button class="button" type="submit" :disabled="savingName || profileFeedback.blocked.value">Save name</button>
      <p v-if="nameSaved" class="saved" role="status">Saved.</p>
    </form>
  </section>

  <section class="panel" aria-labelledby="password-heading">
    <h2 id="password-heading">Change password</h2>
    <p class="muted">You will be signed out everywhere and asked to sign in again.</p>
    <FeedbackBlock :problem="passwordFeedback.problem.value" :notice="passwordFeedback.notice.value" :remaining="passwordFeedback.remaining.value" />
    <form novalidate @submit.prevent="changePassword">
      <FormField id="account-current" v-model="currentPassword" label="Current password" type="password" autocomplete="current-password" :error="passwordErrors.current" />
      <FormField id="account-new" v-model="newPassword" label="New password" type="password" autocomplete="new-password" hint="15 to 128 characters." :error="passwordErrors.next" />
      <button class="button" type="submit" :disabled="changingPassword || passwordFeedback.blocked.value">Change password</button>
    </form>
  </section>

  <ApiKeysSection v-if="showApiKeys" />

  <section class="panel" aria-labelledby="signout-heading">
    <h2 id="signout-heading">Session</h2>
    <button type="button" class="button button-quiet" @click="signOut">Sign out</button>
  </section>
</template>

<style scoped>
.panel {
  margin-bottom: 14px;
}

dl {
  display: grid;
  grid-template-columns: max-content 1fr;
  gap: 4px 12px;
  margin: 0 0 12px;
}

dt {
  color: var(--muted);
}

dd {
  margin: 0;
}

.saved {
  margin: 8px 0 0;
}
</style>
