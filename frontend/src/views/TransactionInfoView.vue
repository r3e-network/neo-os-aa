<template>
  <section class="sa-page sa-width archive-page">
    <h1>{{ t('archive.title') }}</h1>
    <p class="sa-lead">{{ t('archive.notice') }}</p>
    <p v-if="loading" role="status">{{ t('archive.loading') }}</p>
    <p v-if="error" role="alert">{{ t(error) }}</p>
    <template v-if="draft && !loading">
      <section class="panel">
        <h2>{{ t('archive.fields') }}</h2>
        <dl class="records">
          <div v-for="item in recordItems" :key="item.label">
            <dt>{{ item.label }}</dt>
            <dd>{{ item.value }}</dd>
          </div>
        </dl>
      </section>
      <TransactionReference v-if="transactionId" :hash="transactionId" recorded />
      <section v-if="links.length" class="panel">
        <h2>{{ t('archive.links') }}</h2>
        <CopyableField v-for="link in links" :key="link.url" :label="t('archive.' + link.key + 'Label')"
          :value="link.url" :copy-aria-label="link.label" />
        <template v-if="ownsLinks">
          <p class="link-help">{{ t('archive.linkNotice') }}</p>
          <div class="management">
            <button type="button" :disabled="rotating" @click="rotateLink('rotateCollaboratorLink')">
              {{ t('archive.rotateCollaborator') }}
            </button>
            <button type="button" :disabled="rotating" @click="rotateLink('rotateOperatorLink')">
              {{ t('archive.rotateOperator') }}
            </button>
          </div>
          <OperatorKeyBackupPanel v-if="OPERATIONS_RUNTIME.collaborationEnabled"
            :key="draft.operator_slug" :share-slug="draft.share_slug" :access-slug="draft.operator_slug" />
        </template>
      </section>
    </template>
    <div class="return-links">
      <RouterLink :to="{ name: 'console' }">{{ t('archive.backConsole') }} →</RouterLink>
      <RouterLink :to="{ name: 'native-account' }">{{ t('native.lookupTitle') }} →</RouterLink>
    </div>
  </section>
</template>

<script setup>
import { computed, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { useI18n } from '@/i18n';
import TransactionReference from './TransactionInfoView/TransactionReference.vue';
import { OPERATIONS_RUNTIME } from '@/config/operationsRuntime.js';
import { createDraftStore } from '@/features/operations/drafts.js';
import { createOperatorMutationTransport } from '@/features/operations/operatorMutationTransport.js';
import { buildDraftCollaborationUrl, buildDraftShareUrl } from '@/features/operations/shareLinks.js';
import { extractLatestTransactionId } from '@/features/operations/explorer.js';
import OperatorKeyBackupPanel from '@/features/operations/components/OperatorKeyBackupPanel.vue';
import CopyableField from '@/components/common/CopyableField.vue';

const props = defineProps({ draftId: { type: String, default: '' } });
const route = useRoute();
const router = useRouter();
const { t } = useI18n();
const store = createDraftStore({ operatorMutationTransport: createOperatorMutationTransport() });
const draft = ref(null);
const loading = ref(false);
const rotating = ref(false);
const error = ref('');
const access = computed(() => (typeof route.query.access === 'string' ? route.query.access : ''));
const ownsLinks = computed(() => Boolean(draft.value?.operator_slug && draft.value.operator_slug === access.value));
const recordItems = computed(() => [
  { label: t('sharedDraft.draftIdLabel', 'Draft ID'), value: draft.value?.draft_id || props.draftId },
  { label: t('archive.recordedStatus', 'Recorded status'), value: draft.value?.status || '—' },
  { label: t('sharedDraft.targetContract', 'Target contract'), value: draft.value?.operation_body?.targetContract || '—' },
  { label: t('sharedDraft.methodLabel', 'Method'), value: draft.value?.operation_body?.method || '—' },
  { label: t('archive.recordedSignatures', 'Recorded signatures (not verified)'), value: Array.isArray(draft.value?.signatures) ? draft.value.signatures.length : 0 },
]);
const links = computed(() => {
  const slug = draft.value?.share_slug;
  if (!slug) return [];
  const origin = window.location.origin;
  const items = [{ key: 'read', label: t('archive.readLink', 'Copy read link'), url: buildDraftShareUrl(origin, slug) }];
  const collaborator = draft.value?.collaboration_slug;
  if (collaborator && (ownsLinks.value || collaborator === access.value)) {
    items.push({ key: 'collaborator', label: t('archive.collaboratorLink', 'Copy collaborator link'), url: buildDraftCollaborationUrl(origin, slug, collaborator) });
  }
  if (ownsLinks.value) {
    items.push({ key: 'operator', label: t('archive.operatorLink', 'Copy operator link'), url: buildDraftCollaborationUrl(origin, slug, draft.value.operator_slug) });
  }
  return items;
});
const transactionId = computed(() => extractLatestTransactionId(draft.value?.metadata?.activity));

watch([() => props.draftId, access], async ([slug, accessSlug], _, onCleanup) => {
  let current = true;
  onCleanup(() => { current = false; });
  draft.value = null;
  error.value = '';
  loading.value = Boolean(slug);
  if (!slug) return;
  try {
    const record = await store.loadDraft(slug, { accessSlug });
    if (!current) return;
    draft.value = record;
    if (!record) error.value = 'archive.notFound';
  } catch {
    if (current) error.value = 'archive.notFound';
  } finally {
    if (current) loading.value = false;
  }
}, { immediate: true });

async function rotateLink(mutation) {
  if (!ownsLinks.value || rotating.value) return;
  const slug = props.draftId;
  const accessSlug = access.value;
  const stillCurrent = () => props.draftId === slug && access.value === accessSlug;
  rotating.value = true;
  error.value = '';
  try {
    const updated = await store[mutation](slug, { accessSlug });
    if (!stillCurrent()) return;
    if (!updated?.operator_slug) throw new Error('missing_operator_link');
    if (updated.operator_slug !== accessSlug) {
      await router.replace({ query: { ...route.query, access: updated.operator_slug } });
    } else {
      draft.value = updated;
    }
  } catch {
    if (stillCurrent()) error.value = 'archive.rotateFailed';
  } finally {
    rotating.value = false;
  }
}
</script>

<style scoped>
.archive-page { max-width: 60rem; }
.panel, .reference, [role=alert], [role=status] { margin-top: 1.5rem; }
.panel { background: white; border: 1px solid var(--sa-line); border-radius: .85rem; padding: clamp(1rem, 3vw, 2rem); }
h2 { font-weight: 660; font-size: 1.35rem; margin-bottom: .8rem; }
.records { display: grid; gap: 1.1rem 2rem; grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr); }
dt, .link-help { color: var(--sa-body); font-size: .94rem; line-height: 1.6; }
dd { margin-top: .2rem; font-weight: 600; overflow-wrap: anywhere; }
.records div:first-child dd, .records div:nth-child(3) dd { font-family: ui-monospace, monospace; font-size: .94rem; }
.copy-field { padding-block: .8rem; }
.copy-field + .copy-field, .link-help { border-top: 1px solid var(--sa-line); }
.link-help { padding-top: 1rem; }
.management, .return-links { display: flex; align-items: center; flex-wrap: wrap; gap: .75rem; margin-top: 1rem; }
.management button, .return-links a { display: inline-flex; align-items: center; font-weight: 600; color: var(--sa-jade); min-height: 2.85rem; }
.management button { padding: .6rem 1rem; font-size: .94rem; border: 1px solid #88aa9f; border-radius: .5rem; }
.management button:hover { background: var(--sa-mint); }
.management button:disabled { opacity: .6; }
.return-links a { margin-right: 1.2rem; }
.return-links a:hover { text-decoration: underline; }
[role=alert] { padding: 1.2rem; border-left: 3px solid #a55602; color: #78420b; background: #fff8ef; }
@media (max-width: 38rem) {
  .records { grid-template-columns: 1fr; }
  .management button { width: 100%; justify-content: center; }
}
</style>
