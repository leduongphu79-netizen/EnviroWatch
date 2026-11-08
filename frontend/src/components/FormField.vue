<script setup lang="ts">
import { computed } from 'vue';

const props = defineProps<{
  id: string;
  label: string;
  type: string;
  autocomplete: string;
  error?: string | undefined;
  hint?: string;
}>();

const model = defineModel<string>({ required: true });

const hintId = computed(() => `${props.id}-hint`);
const errorId = computed(() => `${props.id}-error`);
const describedBy = computed(() => {
  const ids = [props.hint ? hintId.value : '', props.error ? errorId.value : ''].filter(Boolean);
  return ids.length > 0 ? ids.join(' ') : undefined;
});
</script>

<template>
  <div class="field">
    <label :for="id">{{ label }}</label>
    <input
      :id="id"
      v-model="model"
      :type="type"
      :autocomplete="autocomplete"
      :aria-invalid="error ? 'true' : undefined"
      :aria-describedby="describedBy"
    />
    <p v-if="hint" :id="hintId" class="field-hint">{{ hint }}</p>
    <p v-if="error" :id="errorId" class="field-error">{{ error }}</p>
  </div>
</template>

<style scoped>
.field {
  margin-bottom: 14px;
}

label {
  display: block;
  margin-bottom: 4px;
  font-weight: 600;
}

input {
  width: 100%;
  min-height: 36px;
  padding: 6px 10px;
  font: inherit;
  border: 1px solid var(--muted);
  border-radius: 6px;
}

input[aria-invalid='true'] {
  border-color: var(--error);
}

.field-hint {
  margin: 4px 0 0;
  font-size: 12.5px;
  color: var(--muted);
}

.field-error {
  margin: 4px 0 0;
  color: var(--error);
}
</style>
