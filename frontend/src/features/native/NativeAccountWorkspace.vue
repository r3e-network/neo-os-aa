<template>
  <div class="sa-width sa-page space-y-6">
    <header>
      <h1>{{ t('nativeInspector.heading') }}</h1>
      <div class="intro-actions">
        <p class="sa-lead">{{ t('nativeInspector.lead') }}</p>
        <button type="button" @click="focusAccount">{{ t('nativeInspector.localShortcut') }} <span aria-hidden="true">↓</span></button>
      </div>
      <section class="read-only" aria-labelledby="native-write-title">
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 10V7a5 5 0 0 1 10 0v3M4 10h16v11H4zM12 14v3"/></svg>
        <h2 id="native-write-title" class="sr-only">{{ t('nativeInspector.disabledTitle') }}</h2>
        <p>{{ t('nativeInspector.disabledBody') }}</p>
      </section>
    </header>

    <div class="steps">
      <form class="native-panel space-y-4" @submit.prevent="verify">
        <div>
          <h2><span>1</span> {{ t('nativeInspector.step1Title') }}</h2>
          <p class="mt-1 text-sm leading-6 text-slate-600" id="native-trust-help">
            {{ t('nativeInspector.step1Help') }}
          </p>
          <p v-if="hosted" class="mt-2 text-sm leading-6 text-slate-600">
            {{ t('nativeInspector.hostedNote') }}
          </p>
        </div>
        <div class="grid gap-3">
          <label class="native-field">{{ t('nativeInspector.rpcLabel') }}
            <input v-model.trim="settings.endpoint" required type="url" autocomplete="off" spellcheck="false" placeholder="http://127.0.0.1:10332" aria-describedby="native-trust-help" />
          </label>
          <label class="native-field">{{ t('nativeInspector.magicLabel') }}
            <input v-model.trim="settings.magic" required inputmode="numeric" maxlength="10" autocomplete="off" />
          </label>
          <label class="native-field">{{ t('nativeInspector.activationLabel') }}
            <input v-model.trim="settings.activation" required inputmode="numeric" maxlength="10" autocomplete="off" />
          </label>
          <label class="native-field">{{ t('nativeInspector.genesisLabel') }}
            <input v-model.trim="settings.genesis" required maxlength="66" autocomplete="off" spellcheck="false" class="font-mono" />
          </label>
        </div>
        <div class="grid gap-3">
          <button type="submit" class="btn-primary" :disabled="!!pending">{{ pending === 'verify' ? t('nativeInspector.checkingEndpoint') : t('nativeInspector.verifyEndpoint') }}</button>
          <span class="text-center break-words text-sm text-slate-600" role="status" data-testid="native-network-state">
            {{ network ? `${t('nativeInspector.checksPassedPrefix')} ${network.magic} · HF_Iara ${network.activation} · ${t('nativeInspector.checkedAtBlock')} ${network.height}` : t('nativeInspector.noVerifiedEndpoint') }}
          </span>
        </div>
        <div v-if="network" class="border-t border-slate-200 pt-3 text-xs text-slate-600">
          <p>
            {{ t('nativeInspector.storagePriceLabel') }} <strong>{{ network.storagePrice }} datoshi</strong> {{ t('nativeInspector.heightBoundNote') }}
          </p>
        </div>
        <p class="text-xs leading-5 text-slate-500">
          {{ t('nativeInspector.verifyFootnote') }}
        </p>
      </form>
      <form class="native-panel space-y-4" @submit.prevent="lookup">
        <div>
          <h2><span>2</span> {{ t('nativeInspector.step2Title') }}</h2>
          <p id="native-account-help" class="mt-1 text-sm leading-6 text-slate-600">
            {{ t('nativeInspector.step2Help') }}
          </p>
        </div>
        <label class="native-field">{{ t('nativeInspector.lookupLabel') }}
          <textarea ref="accountField" v-model.trim="accountId" rows="2" required autocomplete="off" autocapitalize="off"
            spellcheck="false" class="font-mono" aria-describedby="native-account-help"
            @keydown.enter.exact.prevent="submitAccount" />
        </label>
        <button type="submit" class="btn-primary" :disabled="!network || !!pending || !accountId">{{ pending === 'lookup' ? t('nativeInspector.readingAccount') : t('nativeInspector.lookupButton') }}</button>
        <div v-if="preview" class="offline" data-testid="native-local-preview">
          <strong>{{ t('nativeInspector.localTitle') }}</strong>
          <code class="native-value">{{ preview.address }}</code>
          <p>{{ t('nativeInspector.localHelp') }}</p>
          <details>
            <summary>{{ t('nativeInspector.scriptLabel') }}</summary>
            <code class="native-value">{{ preview.verificationScript }}</code>
          </details>
        </div>
        <div class="border-t border-slate-200 pt-4 text-sm leading-6 text-slate-600">
          <p v-if="!preview">{{ t('comparison.lookupHint') }}</p>
          <RouterLink to="/docs?doc=compare" target="_blank" rel="noopener" class="inline-flex min-h-11 items-center gap-2 font-semibold text-emerald-800 hover:underline">
            {{ t('comparison.link') }} <span aria-hidden="true">↗</span>
          </RouterLink>
        </div>
      </form>
    </div>

    <details v-if="network" class="scheme-quotes rounded-2xl border border-slate-300 bg-white px-5 py-4 text-sm text-slate-600">
      <summary class="cursor-pointer font-semibold text-slate-950">{{ t('nativeInspector.schemeDetails') }}</summary>
      <p class="my-3 leading-6">{{ t('comparison.feeScope') }}</p>
      <dl>
        <div v-for="scheme in network.schemeStatuses" :key="scheme.id" :data-scheme-id="scheme.id">
          <dt>#{{ String(scheme.id).padStart(2, '0') }} {{ scheme.name }}</dt>
          <dd>{{ t('nativeInspector.scheme' + scheme.statusLabel) }}</dd>
          <dd v-if="scheme.registrationBytes !== null" class="price">
            {{ scheme.registrationBytes.toLocaleString(locale) }} B · <strong>{{ scheme.registerKeyFeeGas }} GAS</strong>
          </dd>
          <dd v-if="scheme.id === 3 && scheme.registrationBytes !== null" class="col-span-full">
            <UovRegistrationNotice />
          </dd>
        </div>
      </dl>
    </details>

    <SessionStoragePlanner v-if="network" :network="network" />

    <p v-if="error && !sessionError" role="alert" class="rounded-xl border border-amber-300 bg-amber-50 p-4 text-sm text-amber-950">{{ errorText }}</p>

    <section v-if="view" data-testid="native-account-summary" class="native-panel space-y-5" aria-labelledby="native-result-title">
      <div class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <p class="text-sm text-slate-600">{{ t('nativeInspector.networkPrefix') }} {{ view.network.magic }} · {{ t('nativeInspector.blockPrefix') }} {{ view.ledgerHeight }}</p>
          <h2 id="native-result-title" class="mt-1 text-xl font-semibold text-slate-950">{{ formatAccountStatus(view.account) }}</h2>
        </div>
        <span
          data-testid="pq-protection-badge"
          class="rounded-full px-3 py-1 text-xs font-semibold"
          :class="view.pqStatus.pqProtected ? 'bg-emerald-100 text-emerald-900' : 'bg-amber-100 text-amber-900'"
        >
          {{ view.pqStatus.pqProtected ? t('nativeInspector.pqProtected') : t('nativeInspector.notPqProtected') }}
        </span>
      </div>

      <!-- An unregistered lookup explains who would pay. The read-only inspector
           cannot quote a plan, establish eligibility or switch the fee payer.
           Keep ordinary fees on included faults separate from Paymaster rules. -->
      <p v-if="view.account.exists" class="text-sm text-slate-600">{{ quorumSummary(view) }}</p>
      <div v-else data-testid="opening-fees" class="space-y-3 text-sm leading-6 text-slate-700">
        <p class="text-amber-900">{{ t('nativeInspector.unregisteredWarning') }}</p>
        <dl class="grid gap-3 md:grid-cols-2 md:gap-6">
          <div>
            <dt class="font-semibold text-slate-950">{{ t('nativeInspector.openingFeesTitle') }}</dt>
            <dd>{{ t('nativeInspector.openingFees') }}</dd>
          </div>
          <div>
            <dt class="font-semibold text-slate-950">{{ t('nativeInspector.paymasterTitle') }}</dt>
            <dd>{{ t('nativeInspector.paymasterFees') }}</dd>
          </div>
        </dl>
        <p>{{ t('nativeInspector.openingRetry') }}</p>
      </div>

      <dl v-if="view.account.exists" data-testid="signing-roles"
        class="grid gap-4 rounded-xl bg-emerald-50 p-4 text-sm sm:grid-cols-2 sm:gap-6">
        <div>
          <dt class="font-medium text-emerald-800">{{ t('nativeInspector.paymentRole') }}</dt>
          <dd class="mt-1 font-semibold text-slate-950">
            {{ view.account.mode === 1
              ? formatQuorum('nativeInspector.rosterQuorum', view.account.thresholdM, view.account.members.length)
              : view.account.custody.schemeName }}
          </dd>
          <dd class="mt-1 text-slate-700">{{ view.account.mode === 1 ? t('nativeInspector.fallbackHelp') : t('nativeInspector.singleHelp') }}</dd>
        </div>
        <div>
          <dt class="font-medium text-emerald-800">{{ t('nativeInspector.recoveryRole') }}</dt>
          <dd class="mt-1 font-semibold text-slate-950">
            {{ view.recovery?.guardianThresholdM
              ? formatQuorum('nativeInspector.guardianQuorum', view.recovery.guardianThresholdM, view.recovery.guardianDetails.length)
              : t('nativeInspector.notConfigured') }}
          </dd>
          <dd class="mt-1 text-slate-700">{{ view.recovery?.guardianThresholdM ? t('nativeInspector.guardianHelp') : t('nativeInspector.noGuardianHelp') }}</dd>
        </div>
      </dl>

      <div class="identity-fields">
        <CopyableField :label="view.account.exists ? t('nativeInspector.receivingAddressLabel') : t('nativeInspector.derivedAddressLabel')"
          :value="view.address" :copy-aria-label="t('nativeInspector.copyAddress')" />
        <CopyableField :label="t('nativeInspector.accountIdLabel')" :value="`0x${view.accountId}`"
          :copy-aria-label="t('nativeInspector.copyId')" />
      </div>

      <dl class="grid gap-4 text-sm sm:grid-cols-2">
        <div><dt class="font-semibold">{{ t('nativeInspector.neoBalanceLabel') }}</dt><dd class="native-value">{{ view.balances.neo }} NEO</dd></div>
        <div><dt class="font-semibold">{{ t('nativeInspector.gasBalanceLabel') }}</dt><dd class="native-value">{{ view.balances.gas }} GAS</dd></div>
      </dl>

      <details class="border-t border-slate-200 pt-3 text-sm">
        <summary class="cursor-pointer font-semibold text-slate-700">{{ t('nativeInspector.technicalDetails') }}</summary>
        <CopyableField class="mt-4" :label="t('nativeInspector.scriptLabel')" :value="view.verificationScript"
          :copy-aria-label="t('nativeInspector.copyScript')" />
        <dl class="mt-3 grid gap-4 sm:grid-cols-2">
          <div class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.proxyScriptHashLabel') }}</dt><dd class="native-value">{{ view.proxyScriptHash }}</dd></div>
          <template v-if="view.account.exists">
            <div><dt class="font-semibold">{{ t('nativeInspector.authModeLabel') }}</dt><dd>{{ locale === 'en' ? view.account.modeLabel : formatAccountStatus(view.account) }}</dd></div>
            <div><dt class="font-semibold">{{ t('nativeInspector.epochGenLabel') }}</dt><dd>{{ view.account.epoch }} / {{ view.account.rosterGen }}</dd></div>
            <div><dt class="font-semibold">{{ t('nativeInspector.sessionEpochLabel') }}</dt><dd>{{ view.account.sessionEpoch }}</dd></div>
            <div><dt class="font-semibold">{{ view.account.mode === 1 ? t('nativeInspector.fallbackSchemeLabel') : t('nativeInspector.custodySchemeLabel') }}</dt><dd>#{{ view.account.custody.schemeId }} {{ view.account.custody.schemeName }} ({{ view.account.custody.family }})</dd></div>
            <div class="sm:col-span-2"><dt class="font-semibold">{{ view.account.mode === 1 ? t('nativeInspector.fallbackKeyHashLabel') : t('nativeInspector.custodyKeyHashLabel') }}</dt><dd class="native-value">{{ view.account.custody.keyHash }}</dd></div>
          </template>
        </dl>
      </details>

      <div v-if="view.account.exists && view.account.mode === 1">
        <h3 class="font-semibold text-slate-950">{{ t('nativeInspector.thresholdRosterHeading') }} ({{ view.account.thresholdM }}-of-{{ view.account.members.length }})</h3>
        <ul class="mt-2 space-y-2">
          <li v-for="(member, index) in view.account.members" :key="member.keyHash" class="rounded-lg border border-slate-200 p-3 text-sm">
            <div class="flex flex-wrap items-center justify-between gap-2">
              <span class="font-semibold">{{ t('nativeInspector.signerPrefix') }} #{{ index + 1 }} · {{ member.schemeName }} ({{ member.family }})</span>
              <span class="text-xs text-slate-600">{{ t('nativeInspector.schemePrefix') }} #{{ member.schemeId ?? '?' }}</span>
            </div>
            <p class="mt-1 native-value text-xs text-slate-700">{{ member.keyHash }}</p>
          </li>
        </ul>
      </div>

      <div
        v-if="view.account.exists && view.account.pendingChange && view.recovery?.pendingRecovery"
        data-testid="pending-governance-impact"
        class="border-l-4 border-emerald-600 pl-4 text-sm leading-relaxed text-slate-700"
      >
        <h3 class="font-semibold text-slate-950">{{ t('nativeInspector.concurrentRequests') }}</h3>
        <p class="mt-1">{{ t('nativeInspector.concurrentEffects') }}</p>
      </div>

      <div v-if="view.account.exists && view.account.pendingChange" class="rounded-lg border border-sky-200 bg-sky-50 p-4 text-sm">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h3 class="font-semibold text-sky-950">{{ t('nativeInspector.pendingThresholdHeading') }}</h3>
          <span
            class="rounded-full px-2.5 py-0.5 text-xs font-semibold"
            :class="transitionBadgeClass(view.account.pendingChange)"
          >
            {{ transitionBadgeLabel(view.account.pendingChange) }}
          </span>
        </div>
        <p class="mt-1 text-sky-900">{{ proposalSummary(view.account.pendingChange) }}</p>
        <dl class="mt-2 grid gap-2 sm:grid-cols-2 text-xs text-sky-900">
          <div v-if="view.account.pendingChange.thresholdM === 0" data-testid="threshold-exit-target" class="sm:col-span-2">
            <dt class="font-semibold">{{ t('nativeInspector.thresholdExitTarget') }}</dt>
            <dd class="mt-1">#{{ view.account.custody.schemeId }} {{ view.account.custody.schemeName }}</dd>
            <dd class="native-value">{{ view.account.pendingChange.members[0] }}</dd>
          </div>
          <div class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.requestIdLabel') }}</dt><dd class="native-value">{{ view.account.pendingChange.rid }}</dd></div>
        </dl>
        <ExecutionWindow :record="view.account.pendingChange" :reported-block-ms="view.network.reportedBlockMs" />
      </div>

      <div v-if="view.account.exists" class="border-t border-slate-200 pt-4 text-sm">
        <h3 class="font-semibold text-slate-950">{{ t('nativeInspector.guardiansHeading') }}</h3>
        <template v-if="view.recovery && view.recovery.guardianThresholdM > 0">
          <p class="mt-1 text-slate-600">
            {{ view.recovery.guardianThresholdM }}-of-{{ view.recovery.guardianDetails.length }} {{ t('nativeInspector.guardianQuorumSuffix') }} {{ view.recovery.guardianGen }}
          </p>
          <ul class="mt-2 space-y-2">
            <li v-for="(g, index) in view.recovery.guardianDetails" :key="g.keyHash" class="rounded-lg border border-slate-200 p-3 text-sm">
              <div class="flex flex-wrap items-center justify-between gap-2">
                <span class="font-semibold">{{ t('nativeInspector.guardianPrefix') }} #{{ index + 1 }} · {{ g.schemeName }} ({{ g.family }})</span>
                <span class="text-xs text-slate-600">{{ t('nativeInspector.schemePrefix') }} #{{ g.schemeId }}</span>
              </div>
              <p class="mt-1 native-value text-xs text-slate-700">{{ g.keyHash }}</p>
            </li>
          </ul>
        </template>
        <p v-else class="mt-1 text-slate-600">
          {{ view.account.mode === 0 ? t('nativeInspector.noGuardiansSingleKeyWarning') : t('nativeInspector.notConfigured') }}
          <span v-if="view.recovery" class="ml-1 text-xs text-slate-500">· guardianGen {{ view.recovery.guardianGen }}</span>
        </p>

        <div v-if="view.recovery?.pendingRecovery" class="mt-3 rounded-lg border border-amber-300 bg-amber-50 p-4 text-sm text-amber-950">
          <div class="flex flex-wrap items-center justify-between gap-2">
            <h4 class="font-semibold">{{ t('nativeInspector.pendingRecoveryHeading') }}</h4>
            <span
              class="rounded-full px-2.5 py-0.5 text-xs font-semibold"
              :class="transitionBadgeClass(view.recovery.pendingRecovery)"
            >
              {{ transitionBadgeLabel(view.recovery.pendingRecovery) }}
            </span>
          </div>
          <p class="mt-1">{{ t('nativeInspector.targetSchemePrefix') }} #{{ view.recovery.pendingRecovery.targetSchemeId }} ({{ view.recovery.pendingRecovery.targetSchemeName }})</p>
          <dl class="mt-2 grid gap-2 sm:grid-cols-2 text-xs">
            <div class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.recoveryIdLabel') }}</dt><dd class="native-value">{{ view.recovery.pendingRecovery.rid }}</dd></div>
            <div class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.targetKeyHashLabel') }}</dt><dd class="native-value">{{ view.recovery.pendingRecovery.targetKeyHash }}</dd></div>
          </dl>
          <ExecutionWindow :record="view.recovery.pendingRecovery" :reported-block-ms="view.network.reportedBlockMs" />
        </div>
      </div>

      <div v-if="view.account.exists" class="border-t border-slate-200 pt-4 text-sm">
        <h3 class="font-semibold text-slate-950">{{ t('nativeInspector.sessionHeading') }}</h3>
        <p id="native-session-help" class="mt-1 text-xs leading-5 text-slate-600">
          {{ t('nativeInspector.sessionHelp').replace('{limit}', (network ?? view.network).sessionBatchLimit) }}
        </p>
        <form class="mt-3 space-y-3" @submit.prevent="inspectSession">
          <label class="native-field">{{ t('nativeInspector.sessionKeyHashLabel') }}
            <textarea v-model="sessionKeyHashInput" rows="3" autocomplete="off" spellcheck="false" class="font-mono text-xs leading-5"
              :aria-invalid="sessionError" :aria-describedby="sessionError ? 'native-session-error native-session-help' : 'native-session-help'" placeholder="0x..."></textarea>
          </label>
          <p v-if="sessionError" id="native-session-error" role="alert" class="text-sm text-rose-800">{{ errorText }}</p>
          <button type="submit" class="btn-primary" :disabled="!!pending || !sessionKeyHashInput.trim() || !network">
            {{ pending === 'session' ? t('nativeInspector.readingSession') : t('nativeInspector.inspectSessionButton') }}
          </button>
        </form>
        <p v-if="sessionViews.length" role="status" class="mt-4 text-xs font-semibold text-slate-700">
          {{ t('nativeInspector.checkedAtBlock') }} {{ sessionViews[0].ledgerHeight }} ·
          {{ t('nativeInspector.sessionActiveBadge') }} {{ sessionViews.filter(row => row.active).length }}/{{ sessionViews.length }}
        </p>
        <div v-for="sessionView in sessionViews" :key="sessionView.sessionKeyHash" data-testid="native-session-summary" class="mt-3 rounded-lg border border-slate-200 bg-slate-50 p-3 text-xs">
          <p class="native-value mb-2 text-slate-700">0x{{ sessionView.sessionKeyHash }}</p>
          <template v-if="sessionView.exists">
            <div class="flex flex-wrap items-center justify-between gap-2">
              <span class="font-semibold text-slate-950">{{ sessionView.scopeMode === 2 ? t('nativeInspector.sessionScopeGuard') : t('nativeInspector.sessionScopeDirect') }}</span>
              <span
                class="rounded-full px-2.5 py-0.5 font-semibold"
                :class="sessionView.active ? 'bg-emerald-100 text-emerald-900' : 'bg-rose-100 text-rose-900'"
              >
                {{ sessionView.active ? t('nativeInspector.sessionActiveBadge') : (sessionView.generationMismatch ? t('nativeInspector.sessionStaleBadge') : (sessionView.expired ? t('nativeInspector.sessionExpiredBadge') : t('nativeInspector.sessionSchemeInactiveBadge'))) }}
              </span>
            </div>
            <dl class="mt-2 grid gap-2 sm:grid-cols-2 text-slate-800">
              <div class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.sessionAllowedContractLabel') }}</dt><dd class="native-value">{{ sessionView.allowedContract }}</dd></div>
              <div><dt class="font-semibold">{{ t('nativeInspector.sessionValidUntilLabel') }}</dt><dd>{{ sessionView.validUntilBlock }} ({{ sessionView.blocksRemaining }} {{ t('nativeInspector.blocksLeft') }})</dd></div>
              <div><dt class="font-semibold">{{ t('nativeInspector.sessionMaxFeeLabel') }}</dt><dd>{{ sessionView.maxFeePerTxGas }} GAS</dd></div>
              <div v-if="sessionView.keyScheme" class="sm:col-span-2"><dt class="font-semibold">{{ t('nativeInspector.sessionKeySchemeLabel') }}</dt><dd>#{{ sessionView.keyScheme.schemeId }} {{ sessionView.keyScheme.schemeName }} ({{ sessionView.keyScheme.family }})</dd></div>
            </dl>
          </template>
          <p v-else class="text-slate-700">{{ t('nativeInspector.sessionNotFound') }}</p>
        </div>
      </div>
    </section>
  </div>
</template>

<script setup>
import UovRegistrationNotice from './UovRegistrationNotice.vue';
import { computed, onBeforeUnmount, reactive, ref, watch } from 'vue';
import { useI18n } from '@/i18n';
import { createNativeAccountInspector, InspectorInputError, isLoopbackHost, previewAccountIdentity } from './nativeWorkspace.js';
import CopyableField from '@/components/common/CopyableField.vue';
import ExecutionWindow from './ExecutionWindow.vue';
import SessionStoragePlanner from './SessionStoragePlanner.vue';

const { locale, t } = useI18n();
const settings = reactive({ endpoint: '', magic: '', genesis: '', activation: '' });
const hosted = typeof location !== 'undefined' && !isLoopbackHost(location.hostname);
const accountId = ref('');
const accountField = ref(null);

const sessionKeyHashInput = ref('');
const network = ref(null);
const view = ref(null);
const sessionViews = ref([]);
const pending = ref('');
const error = ref(null);
const sessionError = computed(() => ['invalidSessionHash', 'sessionBatchTooLarge'].includes(error.value?.inputKey));
const errorText = computed(() => error.value instanceof InspectorInputError
  ? t(`nativeInspector.${error.value.inputKey}`, error.value.message)
  : error.value?.message);
const preview = computed(() => (view.value || pending.value === 'lookup') ? null : previewAccountIdentity(accountId.value));
let revision = 0;

function focusAccount() {
  accountField.value.focus({ preventScroll: true });
  accountField.value.scrollIntoView({ block: 'center', behavior: 'instant' });
}

function submitAccount(event) {
  if (!event.isComposing && network.value && !pending.value && accountId.value) event.target.form.requestSubmit();
}

function formatAccountStatus(acc) {
  if (locale.value === 'en') return acc.status;
  if (!acc.exists) return t('nativeInspector.statusUnregistered', acc.status);
  if (acc.mode === 1) {
    return `${t('nativeInspector.statusThresholdPrefix', 'Threshold')} ${acc.thresholdM}/${acc.members.length}`;
  }
  return t('nativeInspector.statusSingleKey', acc.status);
}

function quorumSummary({ account, pqStatus }) {
  if (locale.value === 'en') return pqStatus.reason;
  if (!pqStatus.pqProtected) return `${t('nativeInspector.pqUnconfirmed')} ${pqStatus.reason}`;
  if (account.mode === 0) return t('nativeInspector.pqSingle');
  return t('nativeInspector.pqThreshold')
    .replace('{required}', String(pqStatus.thresholdM - pqStatus.classicCount))
    .replace('{other}', String(pqStatus.classicCount));
}

function formatQuorum(label, required, total) {
  return t(label).replace('{total}', String(total)).replace('{required}', String(required));
}

function proposalSummary(proposal) {
  if (locale.value === 'en') return proposal.actionLabel;
  if (proposal.thresholdM === 0) return t('nativeInspector.disableThreshold');
  return formatQuorum('nativeInspector.applyThreshold', proposal.thresholdM, proposal.members.length);
}

function transitionBadgeLabel(item) {
  if (item.stale) return t('nativeInspector.badgeStale');
  if (item.blocksRemaining === 0) return t('nativeInspector.badgeExpired');
  if (item.nextBlockInWindow) return t('nativeInspector.badgeReady');
  return t('nativeInspector.badgeMaturing');
}

function transitionBadgeClass(item) {
  if (item.stale || item.blocksRemaining === 0) return 'bg-rose-100 text-rose-900';
  if (item.nextBlockInWindow) return 'bg-emerald-100 text-emerald-900';
  return 'bg-slate-200 text-slate-800';
}

function clear(checkAgain) {
  ++revision;
  if (checkAgain) network.value = null;
  pending.value = '';
  view.value = null;
  sessionViews.value = [];
  error.value = null;
}
watch(settings, () => clear(true), { flush: 'sync' });
watch(accountId, () => {
  if (pending.value !== 'verify') clear(false);
}, { flush: 'sync' });
watch(sessionKeyHashInput, () => {
  if (pending.value === 'session') {
    ++revision;
    pending.value = '';
  }
  sessionViews.value = [];
  if (sessionError.value) error.value = null;
}, { flush: 'sync' });
onBeforeUnmount(() => { ++revision; });

async function run(action) {
  if (pending.value || ((action === 'lookup' || action === 'session') && !network.value)) return;
  const request = ++revision;
  if (action !== 'session') view.value = null;
  sessionViews.value = [];
  error.value = null;
  pending.value = action;
  if (action === 'verify') network.value = null;
  try {
    const reader = createNativeAccountInspector(settings);
    let result;
    if (action === 'verify') {
      result = await reader.verify();
      if (request !== revision) return;
      network.value = result;
    } else if (action === 'lookup') {
      result = await reader.lookup(accountId.value);
      if (request !== revision) return;
      view.value = result;
      network.value = result.network;
    } else {
      const hashes = sessionKeyHashInput.value.split(/\r?\n/).filter(line => line.trim());
      result = await reader.inspectSessionKeys(view.value.accountId, hashes);
      if (request !== revision) return;
      sessionViews.value = result;
      network.value = result[0].network;
    }
  } catch (failure) {
    if (request !== revision) return;
    if (!(failure instanceof InspectorInputError)) network.value = null;
    error.value = failure;
  } finally {
    if (request === revision) pending.value = '';
  }
}
const verify = () => run('verify');
const lookup = () => run('lookup');
const inspectSession = () => run('session');
</script>

<style scoped>
.native-panel { border: 1px solid #d6e4e0; background: #fff; padding: clamp(1rem, 2.4vw, 1.75rem); border-radius: .8rem; }
.intro-actions { display: flex; gap: 0 1.1rem; flex-wrap: wrap; align-items: baseline; }
.intro-actions button { min-height: 2.75rem; color: var(--sa-jade); font-weight: 650; }
.intro-actions button:hover { text-decoration: underline; }
.intro-actions button:focus-visible { outline: 2px solid var(--sa-jade); outline-offset: 2px; }
.steps textarea { field-sizing: content; max-height: 7rem; overflow-wrap: anywhere; resize: vertical; line-height: 1.45; }
.read-only { display: flex; gap: .55rem; align-items: start; color: var(--sa-body); font-size: .95rem; margin-block: 1rem 2rem; }
.read-only svg { width: 1.25rem; height: 1.25rem; margin-top: .1em; flex-shrink: 0; fill: none; stroke: currentColor; stroke-width: 1.6; stroke-linejoin: round; }
.steps { display: grid; grid-template-columns: minmax(0, 1.45fr) minmax(0, 1fr); gap: 1.25rem; }
.steps h2 { display: flex; gap: 1rem; align-items: center; color: var(--sa-ink); font-size: 1.4rem; font-weight: 650; }
.steps h2 span { display: grid; place-items: center; width: 2.5rem; height: 2.5rem; border-radius: 50%; background: #dcfbe6; color: #005438; font-weight: 600; font-size: 1.2rem; }
.steps h2 + p { margin-inline-start: 3.5rem; }
.steps .btn-primary { width: 100%; min-height: 3.1rem; font-size: 1rem; }
.steps .btn-primary:disabled { background: #e3ebe8; border-color: transparent; color: #4e625d; opacity: 1; cursor: not-allowed; box-shadow: none; }
.steps .native-field :is(input, textarea) { width: 100%; border-color: #b4c7c2; }
@media (min-width: 60rem) {
  .steps textarea { font-size: .92rem; }
  .steps form:first-child .native-field { display: grid; grid-template-columns: 32% minmax(0, 1fr); align-items: center; gap: 1rem; }
}
@media (max-width: 59.99rem) {
  .steps { grid-template-columns: minmax(0, 1fr); }
}
@media (max-width: 40rem) {
  .steps h2 { font-size: 1.15rem; gap: .65rem; }
  .steps h2 + p { margin: .75rem 0 0; }
  .steps .native-field :is(input, textarea) { font-size: 1rem; }
}
.scheme-quotes dl > div {
  display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center;
  gap: .18rem .7rem; padding-block: .6rem; border-top: 1px solid var(--sa-line);
}
.scheme-quotes dt { font-size: .88rem; color: var(--sa-ink); font-weight: 600; overflow-wrap: anywhere; }
.scheme-quotes dd { font-size: .83rem; }
.scheme-quotes .price { grid-column: 1/-1; font-variant-numeric: tabular-nums; }
.scheme-quotes strong { color: var(--sa-jade); }
@media (min-width: 44rem) {
  .scheme-quotes dl > div { grid-template-columns: minmax(0, 1fr) 8rem 13rem; gap: 1rem; }
  .scheme-quotes .price { grid-column: 3; text-align: right; }
}
.identity-fields { display: grid; gap: 1rem 2rem; grid-template-columns: repeat(auto-fit, minmax(min(100%, 27rem), 1fr)); }
.offline { padding: 1rem; border-radius: .65rem; background: #eef8f4; color: #124e41; font-size: .91rem; line-height: 1.55; }
.offline code { display: block; color: var(--sa-ink); user-select: all; margin-block: .4rem; }
.offline p { color: var(--sa-body); }
.offline summary { cursor: pointer; font-weight: 600; padding-top: .75rem; min-height: 2.75rem; }
.native-panel h2 { letter-spacing: -.015em; }
.native-panel button { min-height: 2.75rem; }
.native-field { display: flex; flex-direction: column; gap: 0.375rem; min-width: 0; font-size: 0.875rem; font-weight: 600; color: #0f172a; }
.native-field :is(input, textarea) { min-width: 0; min-height: 2.75rem; border: 1px solid #819994; border-radius: 0.5rem; background: #fff; padding: 0.5rem 0.75rem; font-weight: 400; }
.native-field :is(input, textarea):focus-visible { outline: 2px solid var(--sa-jade); outline-offset: 2px; border-color: #0f172a; }
.native-value { overflow-wrap: anywhere; font-family: ui-monospace, monospace; }
</style>
