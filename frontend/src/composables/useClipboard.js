import { onUnmounted, ref } from 'vue';

export function useClipboard({ timeout = 1800 } = {}) {
  const state = ref('idle');
  let timer;

  async function copyText(text) {
    if (!text || state.value === 'pending') return;
    clearTimeout(timer);
    state.value = 'pending';
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(text);
      } else {
        const textarea = document.createElement('textarea');
        textarea.value = text;
        textarea.style.position = 'fixed';
        textarea.style.opacity = '0';
        const focused = document.activeElement;
        document.body.appendChild(textarea);
        try {
          textarea.select();
          if (!document.execCommand('copy')) {
            state.value = 'failed';
            return;
          }
        } finally {
          textarea.remove();
          focused?.focus({ preventScroll: true });
        }
      }
    } catch {
      state.value = 'failed';
      return;
    }
    if (state.value !== 'pending') return;
    state.value = 'copied';
    timer = setTimeout(() => { state.value = 'idle'; }, timeout);
  }

  onUnmounted(() => {
    clearTimeout(timer);
    state.value = 'idle';
  });
  return { state, copyText };
}
