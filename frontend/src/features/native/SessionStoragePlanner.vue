<template>
  <details v-if="active.length" class="rounded-2xl border border-slate-300 bg-white px-5 py-4 text-sm text-slate-800" data-testid="session-storage">
    <summary class="cursor-pointer font-semibold text-slate-950">{{ t('nativeInspector.storagePlanner') }}</summary>
    <p class="mt-2 leading-5 text-slate-600">{{ t('nativeInspector.storageScope') }}</p>
    <div class="mt-4 grid gap-3 sm:grid-cols-2">
      <label class="min-w-0 font-semibold">
        {{ t('nativeInspector.storageAlgorithm') }}
        <select v-model="schemeId" class="mt-1 block w-full rounded-lg border border-slate-500 bg-white p-2 font-normal">
          <option v-for="item in active" :key="item.id" :value="item.id">#{{ item.id }} {{ item.name }}</option>
        </select>
      </label>
      <label class="min-w-0 font-semibold">
        {{ t('nativeInspector.storageCount') }}
        <input v-model="count" type="text" inputmode="numeric" :aria-invalid="!quote"
          class="mt-1 block w-full rounded-lg border border-slate-500 p-2 font-normal" />
      </label>
    </div>
    <label class="my-3 flex items-center gap-2">
      <input v-model="registered" type="checkbox" class="size-4 shrink-0 accent-emerald-700" />
      {{ t('nativeInspector.storageRegistered') }}
    </label>
    <UovRegistrationNotice v-if="schemeId === 3 && !registered" />
    <div v-if="registered" class="mb-4 space-y-2">
      <label class="block font-semibold">
        {{ t('nativeInspector.storagePrior') }}
        <select v-model="priorSlot" aria-describedby="session-record-help"
          class="mt-1 block w-full rounded-lg border border-slate-500 bg-white p-2 font-normal sm:w-1/2">
          <option value="empty">{{ t('nativeInspector.storageEmpty') }}</option>
          <option value="staleSession">{{ t('nativeInspector.storageOldSession') }}</option>
          <option value="staleRevocation">{{ t('nativeInspector.storageOldRevocation') }}</option>
        </select>
      </label>
      <p id="session-record-help" class="text-xs leading-5 text-slate-600">{{ t('nativeInspector.storageGeneration') }}</p>
    </div>
    <p v-if="!quote" role="alert" class="text-red-800">{{ t('nativeInspector.storageInvalidCount') }}</p>
    <div v-else aria-live="polite">
      <table class="w-full table-fixed text-right text-xs tabular-nums sm:text-sm">
        <thead class="bg-slate-100 text-slate-700">
          <tr>
            <th scope="col" class="text-left">{{ t('nativeInspector.storageStep') }}</th>
            <th scope="col">{{ t('nativeInspector.storageCharge') }}</th>
            <th scope="col">{{ t('nativeInspector.storageRetained') }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(step, action) in quote" :key="action" class="border-b border-slate-200">
            <th scope="row" class="text-left font-medium">{{ t(labels[action]) }}</th>
            <td class="font-semibold text-emerald-800">{{ formatGas(step.feeDatoshi) }} GAS</td>
            <td>{{ step.retainedBytes }} B</td>
          </tr>
        </tbody>
      </table>
    </div>
    <p class="mt-3 text-xs leading-5 text-slate-600">{{ t('nativeInspector.storageRevocation') }}</p>
  </details>
</template>

<script setup>
import UovRegistrationNotice from './UovRegistrationNotice.vue';
import { computed, ref } from 'vue';
import { useI18n } from '@/i18n';
import { estimateSessionStorage, PREFERRED_PQC_SCHEME_ID } from '../../shared/nativeSmartAccount.mjs';
import { formatGas } from './nativeWorkspace.js';

const props = defineProps({ network: { type: Object, required: true } });
const { t } = useI18n();
const count = ref('1');
// A new public key cannot have an existing slot. Change both assumptions together.
const priorSlot = ref(null);
const registered = computed({
  get: () => priorSlot.value !== null,
  set: value => { priorSlot.value = value ? 'empty' : null; },
});
const labels = computed(() => ({
  grant: registered.value && priorSlot.value !== 'empty' ? 'nativeInspector.storageRegrant' : 'nativeInspector.storageGrant',
  revokeEach: 'nativeInspector.storageRevokeEach',
  revokeAll: 'nativeInspector.storageRevokeAll',
}));
const active = computed(() => props.network.schemeStatuses.filter(row => row.registrationBytes !== null));
const selected = ref(PREFERRED_PQC_SCHEME_ID);
const schemeId = computed({
  get: () => active.value.find(row => row.id === selected.value)?.id ?? active.value[0]?.id,
  set: value => { selected.value = value; },
});
const quote = computed(() => {
  const scheme = active.value.find(row => row.id === schemeId.value);
  if (!scheme || !/^[1-9]\d{0,9}$/.test(count.value) || Number(count.value) > 0xffffffff) return null;
  return estimateSessionStorage(scheme.id, BigInt(props.network.storagePrice), {
    count: Number(count.value), registered: registered.value, priorSlot: priorSlot.value ?? 'empty', schemes: { [scheme.id]: scheme },
  });
});
</script>

<style scoped>
th, td { padding: 0.625rem 0.375rem; overflow-wrap: anywhere; }
</style>
