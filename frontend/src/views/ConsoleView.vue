<template>
  <section class="sa-width sa-page">
    <h1>{{ t('console.title', 'Console') }}</h1>
    <p class="sa-lead">{{ t('native.lookupLead') }}</p>
    <div class="choices">
      <RouterLink :to="{ name: 'native-account' }" class="inspect">
        <div class="art" aria-hidden="true"><svg class="lines" viewBox="0 0 200 200" aria-hidden="true">
          <path v-for="n in 7" :key="n" :transform="`translate(100 100) scale(${1 - n * .105})`"
            d="M-10-96Q0-102 10-96L80-55Q89-50 89-39V39Q89 50 80 55L10 96Q0 102-10 96L-80 55Q-89 50-89 39V-39Q-89-50-80-55Z"
            vector-effect="non-scaling-stroke" />
        </svg></div>
        <h2>{{ t('nav.native') }}</h2>
        <p>{{ t('native.checkEndpointBody') }}</p>
        <span>{{ t('nativeHome.open') }} <span aria-hidden="true">→</span></span>
      </RouterLink>
      <div class="reading">
        <RouterLink v-for="item in chapters" :key="item.key"
          :to="{ name: 'documentation', query: { doc: item.key } }">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 6Q7 2 2 4v15q5-2 10 2 5-4 10-2V4q-5-2-10 2v15"/></svg>
          <div>
            <h2>{{ item.key === 'guide' ? t('console.serviceDocsTitle') : docs[item.key].title }}</h2>
            <p>{{ t(item.body) }}</p>
          </div>
          <span aria-hidden="true">↗</span>
        </RouterLink>
      </div>
    </div>
    <RouterLink class="reference-link" to="/transaction-info">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true"><path d="M5 9h16M3 15h16M10 3 7 21M17 3l-3 18"/></svg>
      {{ t('archive.hashEntry') }} <span aria-hidden="true">→</span>
    </RouterLink>
  </section>
</template>

<script setup>
import { computed } from 'vue';
import { getDocsForLocale } from '@/features/docs/registry';
import { useI18n } from '@/i18n';
const { t, locale } = useI18n();
const docs = computed(() => getDocsForLocale(locale.value));
const chapters = [
  { key: 'guide', body: 'nativeHome.docsBody' },
  { key: 'sdk', body: 'nativeHome.sdkText' },
  { key: 'architecture', body: 'nativeHome.architectureText' },
];
</script>

<style scoped>
.choices { display: grid; grid-template-columns: 1.15fr 1fr; gap: 1.4rem; margin-top: clamp(2rem, 4vw, 3rem); }
.inspect, .reading { border-radius: 1rem; overflow: hidden; }
.inspect { display: flex; flex-direction: column; align-items: start; justify-content: center; position: relative; background: #00442f; color: white; padding: clamp(1.5rem, 4vw, 3.25rem); }
.inspect:hover { background: #003828; }
.art { position: absolute; inset: 0 0 0 63%; overflow: hidden; pointer-events: none; }
.reference-link { display: inline-flex; align-items: center; gap: .65rem; min-height: 2.8rem; margin-top: 1.2rem; font-weight: 600; color: var(--sa-jade); }
.reference-link svg { width: 1.1rem; }
.reference-link:hover { text-decoration: underline; }
.lines { position: absolute; right: -105%; width: 205%; top: 50%; transform: translateY(-50%); fill: none; stroke: #64eeb0; opacity: .8; }
h2 { font-size: 1.25rem; color: inherit; font-weight: 650; letter-spacing: -.025em; }
.inspect h2 { font-size: clamp(1.6rem, 3vw, 2.6rem); }
.inspect p { margin-block: 1rem 2rem; line-height: 1.6; font-size: 1.1rem; max-width: 70%; color: #edfdf6; }
.inspect > span { display: flex; gap: 1rem; background: white; color: var(--sa-ink); border-radius: .6rem; padding: .85rem 1.6rem; font-weight: 600; }
.reading { background: white; border: 1px solid var(--sa-line); padding-inline: clamp(1rem, 2.5vw, 2rem); }
.reading a { display: grid; grid-template-columns: 2rem 1fr auto; align-items: center; gap: 1.3rem; padding-block: 1.6rem; }
.reading a + a { border-top: 1px solid var(--sa-line); }
.reading a:hover { color: var(--sa-jade); }
.reading a:focus-visible { outline: 2px solid var(--sa-jade); outline-offset: -2px; }
.reading p { margin-top: .25rem; font-size: .94rem; color: var(--sa-body); }
.reading svg { fill: none; stroke: var(--sa-jade); stroke-width: 1.6; stroke-linejoin: round; }
.reading span { font-size: 1.45rem; }
@media (max-width: 52rem) {
  .choices { grid-template-columns: 1fr; }
  .reading a { gap: .8rem; padding-block: 1.15rem; }
  .inspect h2 { max-width: 70%; }
}
</style>
