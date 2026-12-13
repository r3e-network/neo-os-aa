<script setup>
import { computed } from 'vue';
import { useI18n } from '@/i18n';

const props = defineProps({
  record: { type: Object, required: true },
  reportedBlockMs: { type: Number, default: null },
});
const { locale, t } = useI18n();
const bounds = computed(() => [
  { label: 'readyHeightLabel', height: props.record.readyHeight, distance: props.record.blocksUntilReady },
  { label: 'expiryHeightLabel', height: props.record.endHeight, distance: props.record.blocksRemaining },
]);
const estimate = computed(() => props.reportedBlockMs !== null && props.record.remainingWindowBlocks > 0);

// Round only the displayed duration. Eligibility always uses the stored block heights.
function duration(blocks) {
  const milliseconds = blocks * props.reportedBlockMs;
  const [unit, scale] = milliseconds >= 86400000 ? ['day', 86400000]
    : milliseconds >= 3600000 ? ['hour', 3600000]
    : milliseconds >= 60000 ? ['minute', 60000]
    : milliseconds >= 1000 ? ['second', 1000] : ['millisecond', 1];
  return new Intl.NumberFormat(locale.value, {
    style: 'unit', unit, unitDisplay: 'long', maximumSignificantDigits: 3,
  }).format(milliseconds / scale);
}
</script>

<template>
  <div class="execution-window">
    <dl>
      <div v-for="bound of bounds" :key="bound.label">
        <dt>{{ t('nativeInspector.' + bound.label) }}</dt>
        <dd>
          {{ bound.height.toLocaleString(locale) }}
          <span v-if="bound.distance && !record.stale">(+{{ bound.distance.toLocaleString(locale) }})</span>
        </dd>
        <dd v-if="estimate && bound.distance">≈ {{ duration(bound.distance) }}</dd>
      </div>
      <div v-if="!record.stale">
        <dt>{{ t('nativeInspector.remainingCandidates') }}</dt>
        <dd>{{ record.remainingWindowBlocks.toLocaleString(locale) }}</dd>
      </div>
    </dl>
    <p v-if="estimate">{{ t('nativeInspector.blockEstimate') }} {{ duration(1) }}</p>
  </div>
</template>

<style scoped>
.execution-window { margin-top: .9rem; padding-top: .8rem; border-top: 1px solid currentColor; border-color: color-mix(in srgb, currentColor 18%, transparent); }
dl { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 11rem), 1fr)); gap: .9rem; }
dt, dd + dd, p { font-size: .84rem; line-height: 1.55; }
dd { font-size: 1.04rem; font-weight: 650; font-variant-numeric: tabular-nums; }
span, dd + dd { font-size: .84rem; font-weight: 450; }
p { margin-top: .65rem; }
</style>
