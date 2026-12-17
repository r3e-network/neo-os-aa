<script setup>
import { useI18n } from '@/i18n';

const { t } = useI18n();
</script>

<template>
  <p role="note" class="my-2 rounded-md border-l-4 border-amber-600 bg-amber-50 px-3 py-2 text-sm leading-6 text-amber-950">
    {{ t('comparison.uovPolicy') }}
  </p>
</template>
