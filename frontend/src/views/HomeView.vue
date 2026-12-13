<template>
  <section class="sa-home-band">
    <div class="intro sa-width">
      <div class="copy">
        <h1>{{ t('nativeHome.title', 'Neo N3 SmartAccount') }}</h1>
        <p class="lead">{{ t('nativeHome.lead') }}</p>
        <div class="actions">
          <RouterLink :to="{ name: 'native-account' }" class="btn-primary">
            {{ t('native.lookupTitle', 'Look up a native account') }}
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 12h18m-8-8 8 8-8 8"/></svg>
          </RouterLink>
          <RouterLink :to="{ name: 'documentation' }" class="btn-secondary">
            {{ t('nav.docs', 'Docs') }}
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 12h18m-8-8 8 8-8 8"/></svg>
          </RouterLink>
        </div>
        <p class="read-only"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2c3.1 1.9 6.1 2.7 9 3v6c0 5.3-3.8 8.9-9 11-5.2-2.1-9-5.7-9-11V5c2.9-.3 5.9-1.1 9-3Z"/></svg>
          {{ t('nativeHome.readOnlyBody') }}
        </p>
      </div>
      <img src="/protocol-links.jpg" width="1254" height="1254" alt="" fetchpriority="high" />
    </div>
    <dl class="benefits sa-width">
      <div v-for="item in benefits" :key="item.name">
        <dt>
          <svg viewBox="0 0 24 24" aria-hidden="true"><path :d="item.icon"/></svg>
          <RouterLink v-if="item.name === 'address'" to="/docs?doc=compare" class="compare">
            {{ t('nativeHome.addressTitle') }}
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12h14m-6-6 6 6-6 6"/></svg>
          </RouterLink>
          <template v-else>{{ t(`nativeHome.${item.name}Title`) }}</template>
        </dt>
        <dd>{{ t(`nativeHome.${item.name}Text`) }}</dd>
      </div>
    </dl>
  </section>
</template>

<script setup>
import { useI18n } from '@/i18n';
const { t } = useI18n();
const benefits = [
  { name: 'address', icon: 'M12 2 2 7l10 5 10-5-10-5ZM2 7v10l10 5 10-5V7M2 12l10 5 10-5M12 12v10' },
  { name: 'signing', icon: 'M10 10a6 6 0 1 1 4 4l-2 2H9v3H6v2H3v-4l7-7ZM17 7h.01' },
  { name: 'recovery', icon: 'M3 4v6h6M3 10a9 9 0 1 1 1 7M12 7v5l3 2' },
];
</script>

<style scoped>
.sa-home-band { background: linear-gradient(110deg, #fcfefd, #eff9f5); }
.intro { display: grid; grid-template-columns: 51% 49%; align-items: center; }
.copy { min-width: 0; padding-block: clamp(2rem, 5vw, 5rem); }
h1 { font-size: min(6.35vw, 5.25rem); letter-spacing: -.055em; line-height: 1.04; font-weight: 700; max-width: 7em; color: var(--sa-ink); }
.lead { margin-top: 1.4rem; max-width: 24em; text-wrap: pretty; font-size: clamp(1.1rem, 1.68vw, 1.42rem); line-height: 1.55; color: #293e39; }
img { display: block; width: 100%; height: auto; mix-blend-mode: multiply; }
.actions { display: flex; align-items: center; gap: 1rem; margin-block: clamp(1.6rem, 3vw, 2.6rem) 1.5rem; }
.actions a { min-height: 3.5rem; font-size: 1.06rem; gap: .85rem; border: 0; box-shadow: none; padding: .75em 1.5em; border-radius: .65rem; }
.actions .btn-secondary { background: transparent; color: #004c38; padding-inline: .8em; }
.actions .btn-secondary:hover { background: #e1f4ec; }
svg { width: 1.25em; height: 1.25em; fill: none; stroke: currentColor; stroke-width: 1.8; stroke-linecap: round; stroke-linejoin: round; flex-shrink: 0; }
.read-only { display: flex; gap: .7rem; font-size: .94rem; color: var(--sa-body); max-width: 30rem; line-height: 1.6; }
.read-only svg { margin-top: .16em; }
.benefits { display: grid; grid-template-columns: repeat(3,1fr); border-top: 1px solid var(--sa-line); padding-block: 2rem; }
.benefits div { padding-inline: 3vw 1vw; }
.benefits div:first-child { padding-left: 0; }
.benefits div + div { border-left: 1px solid var(--sa-line); }
.compare { display: inline-flex; align-items: center; gap: .4rem; color: var(--sa-jade); min-height: 2.75rem; }
.compare:hover { text-decoration: underline; }
.compare svg { width: 1em; height: 1em; color: currentColor; }
dt { min-height: 2.75rem; display: flex; align-items: center; gap: 1rem; font-weight: 650; font-size: 1.25rem; letter-spacing: -.02em; }
dt svg { width: 2rem; height: 2rem; color: #009c53; stroke-width: 1.55; }
dd { margin: .3rem 0 0 3rem; line-height: 1.55; font-size: .94rem; color: var(--sa-body); }
@media (max-width: 54rem) {
  .intro, .benefits { width: min(90%, 35rem); grid-template-columns: 1fr; }
  .copy { padding-bottom: 0; }
  h1 { font-size: min(12.9vw, 5rem); }
  img { width: min(74vw, 20rem); margin: .5rem auto; }
  .actions { gap: .5rem; margin-bottom: 1rem; flex-wrap: wrap; }
  .actions a { padding: .75em .9em; min-height: 3rem; font-size: .94rem; gap: .5em; }
  .benefits { gap: 1.4rem; }
  .benefits div + div { border: 0; padding: 0; }
}
</style>
