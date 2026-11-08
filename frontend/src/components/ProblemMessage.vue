<script setup lang="ts">
import { computed } from 'vue';
import type { ApiError } from '../api/problem';
import { messageForProblem } from '../api/problemMessages';

const props = defineProps<{ error: ApiError }>();

const message = computed(() => messageForProblem(props.error.code));
/** Mang di bao loi cho backend (handoff §1.4). */
const reference = computed(() => props.error.requestId ?? props.error.traceId);
</script>

<template>
  <p class="problem" role="alert">
    {{ message }}
    <span v-if="reference" class="reference">Reference: {{ reference }}</span>
  </p>
</template>

<style scoped>
.problem {
  margin: 0 0 14px;
  color: var(--error);
}

.reference {
  display: block;
  font-size: 12px;
  color: var(--muted);
}
</style>
