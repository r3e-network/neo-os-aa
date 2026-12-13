<script setup>
import { useI18n } from '@/i18n';
import lattice from '@repo/scripts/templates/pq-lattice.jpg';
import { publicationFiles } from './publications';

const { locale, t } = useI18n();
const editions = [
  { protocol: 'SmartAccount', image: '/protocol-links.jpg', key: 'account' },
  { protocol: 'Post-Quantum', image: lattice, key: 'signatures' },
];
</script>

<template>
  <article class="publication-shelf">
    <h1>{{ t('docs.publications') }}</h1>
    <p class="status">{{ t('docs.draftStatus') }}</p>
    <section
      v-for="item in editions" :key="item.protocol"
      :data-protocol="item.protocol" :aria-labelledby="item.key + '-title'"
    >
      <img :src="item.image" alt="" width="210" height="210" />
      <div class="summary">
        <h2 :id="item.key + '-title'">{{ t('docs.' + item.key + 'Title') }}</h2>
        <p>{{ t('docs.' + item.key + 'Summary') }}</p>
      </div>
      <div class="files">
        <a v-for="file in publicationFiles(item.protocol, locale)" :key="file.filename"
          :href="file.url" :data-file="file.filename"
          :aria-label="t('docs.' + file.type) + ' · ' + t('docs.' + item.key + 'Title')"
          :hreflang="locale" :download="file.type === 'paper' ? null : file.filename"
          :target="file.type === 'paper' ? '_blank' : null" rel="noopener">
          {{ t('docs.' + file.type) }}
          <svg viewBox="0 0 20 20" aria-hidden="true">
            <path v-if="file.type === 'paper'" d="M4 16 16 4M5 4h11v11"/>
            <path v-else d="M10 2v11m-5-5 5 5 5-5M3 14v3h14v-3"/>
          </svg>
        </a>
      </div>
    </section>
  </article>
</template>

<style scoped>
.publication-shelf { color: var(--sa-ink); font-family: var(--sa-font); container-type: inline-size; }
h1 { font-size: clamp(1.8rem, 3.1vw, 2.7rem); line-height: 1.16; font-weight: 700; letter-spacing: -.035em; }
.status { margin: .85rem 0 1.8rem; color: var(--sa-body); }
section {
  --accent: var(--sa-jade);
  --tint: #e7f7ef;
  display: grid;
  grid-template-columns: minmax(9rem, 25%) minmax(0, 1fr);
  column-gap: 5%;
  padding-block: 2rem;
  border-top: 1px solid var(--sa-line);
  align-items: center;
}
section[data-protocol="Post-Quantum"] { --accent: #144ab1; --tint: #edf4ff; }
img { width: 100%; height: auto; grid-row: span 2; }
h2 { font-size: clamp(1.55rem, 4cqw, 2.2rem); font-weight: 680; line-height: 1.25; color: var(--accent); letter-spacing: -.025em; }
.summary p { margin-top: .75rem; color: var(--sa-body); line-height: 1.65; font-size: 1.06rem; max-width: 56ch; text-wrap: pretty; }
.files { display: flex; flex-wrap: wrap; align-items: center; gap: .3rem .95rem; margin-top: 1.1rem; }
a { color: var(--accent); display: inline-flex; justify-content: center; align-items: center; gap: .5rem; min-height: 2.85rem; padding: .45rem .35rem; font-size: .95rem; font-weight: 600; }
a:hover { text-decoration: underline; text-underline-offset: .22em; }
a:first-child { background: var(--accent); color: white; border-radius: .55rem; padding-inline: 1rem; }
a:first-child:hover { filter: brightness(.9); }
a:focus-visible { outline: 3px solid var(--accent); outline-offset: 3px; border-radius: .4rem; }
svg { width: 1rem; height: 1rem; stroke: currentColor; fill: none; stroke-linejoin: round; stroke-linecap: round; stroke-width: 1.7; }
@container (max-width: 42rem) {
  section { padding-block: 1.5rem; grid-template-columns: 1fr min(24%, 7rem); column-gap: 4%; }
  .summary { display: contents; }
  img { grid-area: 1 / 2; }
  h2 { grid-area: 1 / 1; text-wrap: balance; }
  .summary p, .files { grid-column: 1 / -1; }
  .summary p { margin-top: .65rem; font-size: 1rem; }
  .files { display: grid; grid-template-columns: 1fr 1fr; gap: .4rem; }
  a { padding-inline: .15rem; font-size: .91rem; background: var(--tint); border-radius: .55rem; }
  a:first-child { grid-column: 1 / -1; }
}
</style>
