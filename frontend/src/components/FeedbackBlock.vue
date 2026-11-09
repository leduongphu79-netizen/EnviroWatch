<script setup lang="ts">
import type { ApiError } from '../api/problem';
import ProblemMessage from './ProblemMessage.vue';
import RetryNotice from './RetryNotice.vue';

defineProps<{
  problem: ApiError | null;
  notice: { message: string; seconds: number } | null;
  remaining: number;
}>();
</script>

<template>
  <RetryNotice v-if="notice && remaining > 0" :message="notice.message" :initial-seconds="notice.seconds" :remaining="remaining" />
  <ProblemMessage v-if="problem" :error="problem" />
</template>
