<script setup>
import { computed } from 'vue';
import { useI18n } from '@/i18n';
import { OPERATIONS_RUNTIME } from '@/config/operationsRuntime.js';
import { buildTransactionExplorerUrl } from '@/features/operations/explorer.js';
import CopyableField from '@/components/common/CopyableField.vue';

const props = defineProps({ hash: { type: String, required: true }, recorded: Boolean });
const { t } = useI18n();
const explorerUrl = computed(() => buildTransactionExplorerUrl(OPERATIONS_RUNTIME.explorerBaseUrl, props.hash));
</script>

<template>
  <section class="reference">
    <CopyableField :key="hash" :label="t('sharedDraft.transactionHash')" :value="hash"
      :copy-aria-label="t('operations.copyTxHash', 'Copy transaction hash')" />
    <p>{{ t(recorded ? 'archive.hashRecorded' : 'archive.hashNotice') }}</p>
    <a v-if="explorerUrl" class="btn-primary" :href="explorerUrl" target="_blank" rel="noopener noreferrer">
      {{ t('archive.openExplorer') }} <span aria-hidden="true">↗</span>
    </a>
  </section>
</template>

<style scoped>
.reference { background: white; border: 1px solid var(--sa-line); border-radius: .85rem; padding: clamp(1rem, 3vw, 2rem); }
p { margin-top: 1.15rem; padding-top: 1rem; border-top: 1px solid var(--sa-line); line-height: 1.6; color: var(--sa-body); }
a { margin-top: 1.25rem; min-height: 2.9rem; gap: .7rem; }
</style>
