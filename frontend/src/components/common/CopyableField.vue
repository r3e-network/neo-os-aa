<script setup>
import { useClipboard } from '@/composables/useClipboard';
import { useI18n } from '@/i18n';

defineProps({
  label: { type: String, required: true },
  value: { type: String, required: true },
  copyAriaLabel: { type: String, required: true },
});
const { t } = useI18n();
const { state, copyText } = useClipboard();
</script>

<template>
  <div class="copy-field">
    <div>
      <p>{{ label }}</p>
      <code>{{ value }}</code>
    </div>
    <button type="button" :aria-label="copyAriaLabel" :disabled="state === 'pending'" @click="copyText(value)">
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <path v-if="state === 'copied'" d="M4 12l5 5L20 6"/>
        <path v-else d="M8 8h12v13H8zM4 16H3V3h12v1"/>
      </svg>
      <span aria-live="polite">{{ state === 'copied' ? t('sharedDraft.copied') : t('sharedDraft.copy') }}</span>
    </button>
    <p v-if="state === 'failed'" role="alert">{{ t('archive.copyError') }}</p>
  </div>
</template>

<style scoped>
.copy-field { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .65rem 1rem; align-items: center; }
p { font-size: .94rem; font-weight: 600; color: var(--sa-body); }
code { display: block; margin-top: .35rem; font-size: .91rem; line-height: 1.6; overflow-wrap: anywhere; user-select: all; }
button { display: inline-flex; align-items: center; justify-content: center; gap: .45rem; color: var(--sa-jade); background: var(--sa-mint); padding-inline: .85rem; min-height: 2.8rem; border-radius: .5rem; font-weight: 600; font-size: .92rem; }
button:hover { background: #d9f4e7; }
svg { width: 1.12rem; height: 1.12rem; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linejoin: round; }
[role="alert"] { grid-column: 1/-1; color: #92400e; }
@media (max-width: 34rem) {
  .copy-field { grid-template-columns: minmax(0, 1fr); }
  button { justify-self: start; }
}
</style>
