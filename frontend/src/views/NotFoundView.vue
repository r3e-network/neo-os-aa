<script setup>
import { useI18n } from '@/i18n';
const { t } = useI18n();
</script>

<template>
  <section class="sa-page sa-width not-found">
    <strong>404</strong>
    <div>
      <h1>{{ t('nav.pageNotFound') }}</h1>
      <p class="sa-lead">{{ t('nav.pageNotFoundDesc') }}</p>
      <nav :aria-label="t('nav.mainNavigation')">
        <RouterLink to="/" class="btn-primary">{{ t('nav.backToHome', 'Back to Home') }}</RouterLink>
        <RouterLink to="/native">{{ t('nav.native') }} →</RouterLink>
        <RouterLink to="/docs">{{ t('nav.docs') }} →</RouterLink>
      </nav>
    </div>
  </section>
</template>

<style scoped>
.not-found { min-height: 49vh; display: flex; align-items: center; justify-content: center; gap: clamp(1.5rem, 5vw, 5rem); }
strong { color: var(--sa-jade); font-size: clamp(5rem, 11vw, 9rem); letter-spacing: -.065em; line-height: 1; }
nav { margin-top: 1.8rem; display: flex; flex-wrap: wrap; align-items: center; gap: .8rem 1.35rem; }
a { display: inline-flex; align-items: center; font-weight: 600; min-height: 2.85rem; }
a:not(.btn-primary) { color: var(--sa-jade); }
a:hover { text-decoration: underline; }
@media (max-width: 50rem) {
  .not-found { flex-direction: column; align-items: start; }
}
</style>
