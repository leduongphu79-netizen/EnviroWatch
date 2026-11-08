<script setup lang="ts">
import { computed, nextTick, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import type { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';
import { useServices } from '../app/services';
import { safeRedirect } from '../auth/redirect';
import FormField from '../components/FormField.vue';
import ProblemMessage from '../components/ProblemMessage.vue';
import RetryNotice from '../components/RetryNotice.vue';
import { useCountdown } from '../composables/useCountdown';
import { classifyAuthProblem, passwordTooShort, type AuthField } from './authForm';

const { identity, clock } = useServices();
const route = useRoute();
const router = useRouter();

const email = ref('');
const displayName = ref('');
const password = ref('');
const errors = reactive<Partial<Record<AuthField, string | undefined>>>({});
const formError = ref<ApiError | null>(null);
const retry = ref<{ message: string; seconds: number } | null>(null);
const submitting = ref(false);
const { remaining, start } = useCountdown(clock);

const blocked = computed(() => remaining.value > 0);
const redirect = computed(() => {
  const raw = route.query['redirect'];
  return safeRedirect(typeof raw === 'string' ? raw : null);
});
const redirectQuery = computed(() => (redirect.value !== null ? { query: { redirect: redirect.value } } : {}));

function focusFirstInvalid(): void {
  void nextTick(() => document.querySelector<HTMLElement>('form [aria-invalid="true"]')?.focus());
}

async function submit(): Promise<void> {
  errors.email = email.value.trim() === '' ? 'Enter your email address.' : undefined;
  errors.displayName = displayName.value.trim() === '' ? 'Enter a display name.' : undefined;
  errors.password = passwordTooShort(password.value) ? messageForProblem('invalid-password') : undefined;
  formError.value = null;
  retry.value = null;
  if (errors.email !== undefined || errors.displayName !== undefined || errors.password !== undefined) {
    focusFirstInvalid();
    return;
  }

  submitting.value = true;
  try {
    await identity.register({ email: email.value, displayName: displayName.value, password: password.value });
    // Email di qua history state, khong len URL: URL nam trong lich su trinh duyet va log.
    await router.push({ name: 'login', ...redirectQuery.value, state: { email: email.value, registered: true } });
  } catch (error) {
    const problem = classifyAuthProblem(error);
    if (problem.kind === 'retry') {
      retry.value = problem;
      start(problem.seconds);
    } else if (problem.kind === 'field') {
      errors[problem.field] = problem.message;
      focusFirstInvalid();
    } else {
      formError.value = problem.error;
    }
  } finally {
    submitting.value = false;
  }
}
</script>

<template>
  <div class="auth-page">
    <h1>Register</h1>
    <RetryNotice v-if="retry && blocked" :message="retry.message" :initial-seconds="retry.seconds" :remaining="remaining" />
    <ProblemMessage v-if="formError" :error="formError" />
    <form novalidate @submit.prevent="submit">
      <FormField id="register-email" v-model="email" label="Email" type="email" autocomplete="email" :error="errors.email" />
      <FormField id="register-name" v-model="displayName" label="Display name" type="text" autocomplete="nickname" :error="errors.displayName" />
      <FormField
        id="register-password"
        v-model="password"
        label="Password"
        type="password"
        autocomplete="new-password"
        hint="15 to 128 characters."
        :error="errors.password"
      />
      <button class="button" type="submit" :disabled="submitting || blocked">Create account</button>
    </form>
    <p>Already registered? <RouterLink :to="{ name: 'login', ...redirectQuery }">Sign in</RouterLink></p>
  </div>
</template>

<style scoped>
.auth-page {
  max-width: 420px;
  margin: 0 auto;
}
</style>
