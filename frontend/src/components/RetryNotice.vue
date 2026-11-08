<script setup lang="ts">
defineProps<{ message: string; initialSeconds: number; remaining: number }>();
</script>

<template>
  <p class="retry" role="alert">
    {{ message }}
    <!-- So dem doi moi giay: chi hien bang mat, khong de trinh doc man hinh doc lien tuc. -->
    <span aria-hidden="true">Try again in {{ remaining }} s.</span>
    <span class="sr-only">Try again in {{ initialSeconds }} seconds.</span>
  </p>
</template>

<style scoped>
.retry {
  margin: 0 0 14px;
  padding: 8px 10px;
  color: var(--warn-ink);
  background: var(--warn-bg);
  border-radius: 6px;
}
</style>
