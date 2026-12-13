<script setup>
import { computed, ref } from 'vue';
import { useI18n } from '@/i18n';
import { measureSingleKeyWitnesses } from '@/shared/nativeSmartAccount.mjs';

const { t, locale } = useI18n();
const schemes = [
  { id: 4, name: 'ML-DSA-65' },
  { id: 1, name: 'ECDSA · secp256r1' },
  { id: 2, name: 'ECDSA · secp256k1' },
];
const selected = ref(schemes[0].id);
const compareFormats = ref(false);
const steps = ['first', 'later', 'change'];
const sizes = computed(() => measureSingleKeyWitnesses(selected.value));
const genericLabel = computed(() => selected.value === 4 ? 'native' : 'generic');
const paths = computed(() => [
  { key: 'classic', label: 'classic', verificationBytes: 40 },
  { key: 'native', label: genericLabel.value, verificationBytes: sizes.value.native.verificationBytes },
  { key: 'smart', label: 'smart', verificationBytes: sizes.value.payment.verificationBytes },
]);
const rows = computed(() => (compareFormats.value ? ['native', 'opening', 'payment'] : ['opening', 'payment']).map(key => ({
  key, label: key === 'native' ? genericLabel.value : key, ...sizes.value[key],
})));
const maximum = computed(() => Math.max(...rows.value.map(row => row.witnessBytes)));
const bytes = n => n.toLocaleString(locale.value) + ' B';
</script>

<template>
  <article class="witness-comparison">
    <h1>{{ t('comparison.title') }}</h1>
    <p class="lead">{{ t('comparison.lead') }}</p>
    <div class="identity">
      <strong>{{ t('comparison.verification') }} · {{ bytes(sizes.payment.verificationBytes) }}</strong>
      <code>proxyScript(accountId)</code>
    </div>
    <ol class="lifecycle">
      <li v-for="(step, index) in steps" :key="step">
        <span aria-hidden="true">0{{ index + 1 }}</span>
        <h2>{{ t('comparison.' + step) }}</h2>
        <p>{{ t('comparison.' + step + 'Body') }}</p>
      </li>
    </ol>
    <label class="toggle">
      <input v-model="compareFormats" type="checkbox">
      {{ t('comparison.compatibility') }}
    </label>
    <div v-if="compareFormats" class="paths">
      <section v-for="path in paths" :key="path.key" :class="path.key">
        <h2>{{ t('comparison.' + path.label) }}</h2>
        <p class="template-size">{{ t('comparison.verification') }} · {{ bytes(path.verificationBytes) }}</p>
        <p>{{ t('comparison.' + path.key + 'Body') }}</p>
      </section>
    </div>
    <figure>
      <figcaption class="controls">
        <strong>{{ t('comparison.chart') }}</strong>
        <label>
          <span>{{ t('comparison.scheme') }}</span>
          <select v-model="selected">
            <option v-for="scheme in schemes" :key="scheme.id" :value="scheme.id">{{ scheme.name }}</option>
          </select>
        </label>
      </figcaption>
      <div aria-live="polite" aria-atomic="true">
        <dl class="bars">
          <div v-for="row in rows" :key="row.key" :class="row.key">
            <dt>{{ t('comparison.' + row.label + 'Row') }}</dt>
            <dd data-size>{{ bytes(row.witnessBytes) }}</dd>
            <dd aria-hidden="true" class="track">
              <span data-bar :style="{ width: row.witnessBytes / maximum * 100 + '%' }"></span>
            </dd>
          </div>
        </dl>
        <dl class="effects">
          <div>
            <dt>{{ t('comparison.saved') }}</dt>
            <dd>{{ bytes(sizes.opening.witnessBytes - sizes.payment.witnessBytes) }}</dd>
            <dd>{{ t('comparison.savings') }}</dd>
          </div>
          <div>
            <dt>{{ t('comparison.storage') }}</dt>
            <dd>{{ bytes(sizes.registrationBytes) }}</dd>
            <dd>{{ t('comparison.entry') }}</dd>
          </div>
        </dl>
      </div>
      <details>
        <summary>{{ t('comparison.detail') }}</summary>
        <p>{{ t('comparison.equation') }}</p>
        <dl>
          <div v-for="row in rows" :key="row.key">
            <dt>{{ t('comparison.' + row.label + 'Row') }}</dt>
            <dd>{{ row.invocationBytes }} + {{ row.verificationBytes }} + {{ row.witnessBytes - row.invocationBytes - row.verificationBytes }} = {{ bytes(row.witnessBytes) }}</dd>
          </div>
        </dl>
      </details>
      <p class="scope">{{ t('comparison.scope') }}</p>
    </figure>
    <RouterLink to="/docs?doc=payments">{{ t('comparison.sequence') }} <span aria-hidden="true">→</span></RouterLink>
  </article>
</template>

<style scoped>
article {
  container-type: inline-size;
  font-family: var(--sa-font);
  color: var(--sa-ink);
  --accent: var(--sa-jade);
  font-variant-numeric: tabular-nums;
}
h1 { font-size: clamp(1.8rem, 3vw, 2.62rem); letter-spacing: -.035em; line-height: 1.15; font-weight: 700; }
p, .effects dd + dd { line-height: 1.6; color: var(--sa-body); text-wrap: pretty; }
.lead { margin: .9rem 0 1.7rem; font-size: 1.06rem; max-width: 65ch; }
.identity {
  background: #063c35; color: white; padding: .95rem 1.3rem;
  border-radius: .55rem; display: flex; gap: .35rem 1.25rem;
  align-items: center; justify-content: space-between; flex-wrap: wrap;
}
.identity code { font-size: .95rem; color: #96f2cd; }
.lifecycle {
  display: grid; grid-template-columns: repeat(3, minmax(0,1fr)); gap: 4%;
  margin: 1.4rem 0 .6rem; list-style: none; padding: 0;
}
.lifecycle li { position: relative; }
.lifecycle li:not(:last-child)::after {
  content: ''; position: absolute; top: .75rem; left: 2.25rem; right: -9%;
  height: 1px; background: #b4d5cc;
}
.lifecycle span { font-weight: 700; color: var(--accent); }
.lifecycle h2 { color: var(--sa-ink); margin: .25rem 0 .3rem; }
.toggle { cursor: pointer; min-height: 2.8rem; font-weight: 600; color: var(--accent); margin-top: .9rem; flex-wrap: nowrap; }
.toggle input { appearance: auto; width: 1.1rem; height: 1.1rem; flex-shrink: 0; accent-color: var(--accent); }
.toggle input:focus-visible { outline: 2px solid var(--accent); outline-offset: 3px; }
.paths, .effects { display: grid; grid-template-columns: repeat(2, minmax(0,1fr)); gap: 1rem 6%; }
.paths { margin-top: .8rem; grid-template-columns: repeat(3, minmax(0, 1fr)); column-gap: 4%; }
.classic { --accent: #47566a; }
.native { --accent: #144ab1; }
section { border-top: 3px solid var(--accent); padding-top: .7rem; }
h2 { font-size: 1.16rem; color: var(--accent); margin-bottom: .1rem; font-weight: 670; }
figure { border-top: 1px solid var(--sa-line); margin-top: .7rem; padding-top: 1.25rem; }
.controls, details dl div { display: flex; justify-content: space-between; align-items: center; gap: .7rem; flex-wrap: wrap; }
.template-size { color: var(--accent); font-size: .9rem; font-weight: 550; margin-bottom: .35rem; }
.controls strong { font-weight: 650; font-size: 1.35rem; letter-spacing: -.02em; }
label { display: flex; align-items: center; gap: .7rem; flex-wrap: wrap; }
label span { color: var(--sa-body); font-size: .95rem; }
select { appearance: auto; border: 1px solid #859d96; border-radius: .45rem; background: white; min-height: 2.8rem; padding: .5rem .8rem; color: var(--sa-ink); }
.bars { display: grid; gap: 1rem; margin: 1.1rem 0 1.5rem; }
.bars > div { display: grid; grid-template-columns: 1fr auto; gap: .34rem .55rem; align-items: end; }
.bars dd { color: var(--accent); font-weight: 670; white-space: nowrap; }
.track { grid-column: 1/-1; background: #ebf0ef; }
.track, .track span { border-radius: .2rem; height: .66rem; }
.track span { display: block; background: var(--accent); }
.effects { padding: 1.2rem 1.4rem; background: #f0f8f4; border-radius: .6rem; font-size: .94rem; }
.effects dt { font-weight: 600; }
.effects dt + dd { font-size: 1.75rem; font-weight: 680; color: var(--accent); margin-bottom: .2rem; }
details { margin: .55rem 0; }
details dl div { padding: .65rem 0; border-bottom: 1px solid var(--sa-line); font-size: .94rem; }
details dd { white-space: nowrap; }
summary, a { color: var(--sa-jade); font-weight: 600; padding: .65rem 0; min-height: 2.8rem; }
summary { cursor: pointer; }
a { margin-top: .75rem; display: inline-block; }
a:hover, summary:hover { text-decoration: underline; }
.scope { font-size: .9rem; }
@container (max-width: 42rem) {
  .paths, .lifecycle { grid-template-columns: 1fr; gap: 1rem; }
  .lifecycle li { padding-inline-start: 2.2rem; }
  .lifecycle span { position: absolute; top: .12rem; left: 0; }
  .lifecycle h2 { margin-top: 0; }
  .lifecycle li:not(:last-child)::after { top: 2rem; left: .55rem; bottom: -.45rem; width: 1px; height: auto; }
}
@container (max-width: 35rem) {
  .effects { grid-template-columns: 1fr; }
  .effects { padding: 1rem; }
  .effects div + div { border-top: 1px solid var(--sa-line); padding-top: .9rem; }
  .bars dt, .bars dd { font-size: .93rem; }
  label, select { width: 100%; }
  label { gap: .32rem; }
}
</style>
