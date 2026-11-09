<script setup lang="ts">
import { computed, nextTick, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import type { ApiError } from '../api/problem';
import { useServices } from '../app/services';
import { safeRedirect } from '../auth/redirect';
import FormField from '../components/FormField.vue';
import ProblemMessage from '../components/ProblemMessage.vue';
import RetryNotice from '../components/RetryNotice.vue';
import { useCountdown } from '../composables/useCountdown';
import { classifyAuthProblem } from './authForm';

const { signIn, clock } = useServices();
const route = useRoute();
const router = useRouter();

const state = router.options.history.state;
const email = ref(typeof state['email'] === 'string' ? state['email'] : '');
const justRegistered = state['registered'] === true;
const passwordChanged = state['passwordChanged'] === true;
const password = ref('');
const errors = reactive<{ email?: string | undefined; password?: string | undefined }>({});
const formError = ref<ApiError | null>(null);
const retry = ref<{ message: string; seconds: number } | null>(null);
const submitting = ref(false);
const { remaining, start } = useCountdown(clock);

const blocked = computed(() => remaining.value > 0);
const redirect = computed(() => {
  const raw = route.query['redirect'];
  return safeRedirect(typeof raw === 'string' ? raw : null);
});
const registerTarget = computed(() => ({ name: 'register', ...(redirect.value !== null ? { query: { redirect: redirect.value } } : {}) }));

function focusFirstInvalid(): void {
  void nextTick(() => document.querySelector<HTMLElement>('form [aria-invalid="true"]')?.focus());
}

async function submit(): Promise<void> {
  errors.email = email.value.trim() === '' ? 'Enter your email address.' : undefined;
  errors.password = password.value === '' ? 'Enter your password.' : undefined;
  formError.value = null;
  retry.value = null;
  if (errors.email !== undefined || errors.password !== undefined) {
    focusFirstInvalid();
    return;
  }

  submitting.value = true;
  try {
    await signIn({ email: email.value, password: password.value });
    await router.replace(redirect.value ?? '/');
  } catch (error) {
    const problem = classifyAuthProblem(error);
    if (problem.kind === 'retry') {
      retry.value = problem;
      start(problem.seconds);
    } else if (problem.kind === 'field') {
      errors[problem.field === 'password' ? 'password' : 'email'] = problem.message;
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
    <h1>Sign in</h1>
    <p v-if="justRegistered" class="success" role="status">Account created. Sign in to continue.</p>
    <p v-if="passwordChanged" class="success" role="status">Password changed. Sign in with your new password.</p>
    <RetryNotice v-if="retry && blocked" :message="retry.message" :initial-seconds="retry.seconds" :remaining="remaining" />
    <ProblemMessage v-if="formError" :error="formError" />
    <form novalidate @submit.prevent="submit">
      <FormField id="login-email" v-model="email" label="Email" type="email" autocomplete="email" :error="errors.email" />
      <FormField id="login-password" v-model="password" label="Password" type="password" autocomplete="current-password" :error="errors.password" />
      <button class="button" type="submit" :disabled="submitting || blocked">Sign in</button>
    </form>
    <p>No account yet? <RouterLink :to="registerTarget">Register</RouterLink></p>
  </div>
</template>

<style scoped>
.auth-page {
  max-width: 420px;
  margin: 0 auto;
}

.success {
  padding: 8px 10px;
  background: #e8f5e9;
  border-radius: 6px;
}
</style>
