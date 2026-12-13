<script setup>
import { computed, ref, watch } from 'vue';
import { useRouter, useRoute } from 'vue-router';
import { useI18n } from '@/i18n';
import { normalizeTransactionId } from '@/features/operations/explorer.js';
import TransactionReference from './TransactionInfoView/TransactionReference.vue';

const props = defineProps({ txid: { type: String, default: '' } });
const router = useRouter();
const route = useRoute();
const { t } = useI18n();
const input = ref('');
const invalid = ref(false);
const hash = computed(() => normalizeTransactionId(props.txid));
const query = computed(() => route.query.network ? { network: route.query.network } : {});

watch(() => props.txid, value => {
  input.value = value;
  invalid.value = Boolean(value && !hash.value);
}, { immediate: true });

function review() {
  const txid = normalizeTransactionId(input.value);
  invalid.value = !txid;
  if (txid) void router.push({ name: 'transaction-info', params: { txid }, query: query.value });
}
</script>

<template>
  <section class="sa-page sa-width reference-page">
    <h1>{{ t('archive.transaction') }}</h1>
    <template v-if="hash">
      <TransactionReference :hash="hash" />
      <RouterLink :to="{ path: '/transaction-info', query }">{{ t('archive.hashOther') }} →</RouterLink>
    </template>
    <template v-else>
      <p class="sa-lead">{{ t('archive.hashLocal') }}</p>
      <form @submit.prevent="review">
        <label for="reference-hash">{{ t('sharedDraft.transactionHash') }}</label>
        <p id="hash-help">{{ t('archive.hashHelp') }}</p>
        <input id="reference-hash" v-model="input" autocomplete="off" spellcheck="false"
          :aria-invalid="invalid" :aria-describedby="invalid ? 'hash-error' : 'hash-help'" @input="invalid = false" />
        <p v-if="invalid" id="hash-error" role="alert">{{ t('archive.hashInvalid') }}</p>
        <button type="submit" class="btn-primary">{{ t('archive.hashAction') }} →</button>
      </form>
    </template>
    <RouterLink :to="{ name: 'native-account' }">{{ t('native.lookupTitle') }} →</RouterLink>
  </section>
</template>

<style scoped>
.reference-page { max-width: 53rem; }
.reference, form { margin-top: 1.8rem; }
form { padding: clamp(1rem,3vw,2rem); border-radius: .85rem; background: white; border: 1px solid var(--sa-line); }
label { font-weight: 650; }
form p { margin-top: .4rem; color: var(--sa-body); }
input { margin-top: 1rem; font: 1rem ui-monospace, monospace; width: 100%; min-height: 3rem; padding: .7rem; border: 1px solid #859e95; border-radius: .45rem; }
input[aria-invalid="true"] { border-color: #92400e; }
[role="alert"] { color: #92400e; }
button { margin-top: 1.3rem; min-height: 3rem; }
.reference-page > a { display: inline-flex; align-items: center; min-height: 2.8rem; margin: .85rem 1.5rem 0 0; color: var(--sa-jade); font-weight: 600; }
a:hover { text-decoration: underline; }
</style>
