<template>
  <div
    class="sa-docs relative min-h-screen bg-white font-sans text-sa-text"
  >

    <div
      class="relative z-10 sa-width py-5 md:py-10"
    >
      <div class="flex flex-col md:flex-row gap-4 md:gap-8">
        <aside
          :aria-label="t('docs.documentationSidebar', 'Documentation sidebar')"
          class="md:w-64 flex-shrink-0"
        >
          <div
            class="md:sticky md:top-24 md:max-h-[calc(100vh-7rem)] overflow-y-auto py-2 md:pr-4"
          >
            <div class="chapter-tools">
              <button type="button" class="chapter-toggle md:hidden"
                :aria-expanded="chaptersOpen" aria-controls="doc-chapters" @click="chaptersOpen = !chaptersOpen">
                {{ t('docs.heading', 'Documentation') }}
                <span aria-hidden="true">{{ chaptersOpen ? '−' : '+' }}</span>
              </button>
              <div class="min-w-0">
                <div class="relative">
                  <input
                    v-model="searchQuery"
                    @focus="chaptersOpen = true"
                    @input="chaptersOpen = true"
                    type="text"
                    :aria-label="
                      t('docs.searchDocumentation', 'Search documentation')
                    "
                    class="w-full rounded-lg border border-sa-border bg-sa-dark px-3 py-2 text-sm text-sa-text placeholder:text-sa-muted transition-all duration-200 focus:border-emerald-700 focus:outline-none focus:ring-2 focus:ring-emerald-700/40"
                    :placeholder="
                      t('docs.searchDocsPlaceholder', 'Search docs...')
                    "
                  />
                  <svg
                    aria-hidden="true"
                    v-if="!searchQuery"
                    class="absolute right-3 top-1/2 -translate-y-1/2 w-4 h-4 text-sa-muted"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                  >
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      stroke-width="2"
                      d="M21 21l-6-6m2-5a7 7 0 11-14 0 7 7 0 0114 0z"
                    ></path>
                  </svg>
                  <button
                    v-else
                    @click="searchQuery = ''"
                    :aria-label="t('docs.clearSearch', 'Clear search')"
                    class="absolute right-3 top-1/2 -translate-y-1/2 text-sa-muted hover:text-sa-text transition-colors duration-200"
                  >
                    <svg
                      aria-hidden="true"
                      class="w-4 h-4"
                      fill="none"
                      stroke="currentColor"
                      viewBox="0 0 24 24"
                    >
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        stroke-width="2"
                        d="M6 18L18 6M6 6l12 12"
                      ></path>
                    </svg>
                  </button>
                </div>
                <p
                  v-if="searchQuery && filteredDocKeys.length === 0"
                  class="mt-2 text-xs text-sa-muted px-2"
                >
                  {{ t("docs.noDocsFound", "No docs found") }}
                </p>
              </div>
            </div>
            <div id="doc-chapters" :class="{ 'max-md:hidden': !chaptersOpen }" class="mt-4">
              <nav class="space-y-1 max-md:max-h-44 max-md:overflow-y-auto">
                <button
                  v-for="key in searchQuery ? filteredDocKeys : Object.keys(docs)"
                  :key="key"
                  @click="selectDoc(key)"
                  :aria-current="activeDoc === key ? 'page' : undefined"
                  :class="[
                    activeDoc === key
                      ? 'bg-emerald-50 text-emerald-800 font-bold border-l-4 border-emerald-700'
                      : 'text-sa-text/75 hover:bg-sa-dark hover:text-sa-text border-l-4 border-transparent font-medium',
                    'w-full flex items-center px-3 py-2.5 text-sm rounded-r-lg transition-all duration-200 text-left focus:outline-none focus-visible:ring-2 focus-visible:ring-emerald-700/40',
                  ]"
                >
                  {{ docs[key]?.title || key }}
                </button>
              </nav>
              <!-- Quick links -->
              <div class="mt-4 pt-4 border-t border-sa-border/60 flex md:block md:space-y-1">
                <router-link
                  to="/"
                  class="flex items-center gap-2 px-3 py-2 text-xs font-semibold text-sa-muted hover:text-sa-text rounded-lg hover:bg-sa-dark transition-all duration-200"
                >
                  <svg
                    aria-hidden="true"
                    class="w-3.5 h-3.5"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                  >
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      stroke-width="2"
                      d="M3 12l2-2m0 0l7-7 7 7M5 10v10a1 1 0 001 1h3m10-11l2 2m-2-2v10a1 1 0 01-1 1h-3m-6 0a1 1 0 001-1v-4a1 1 0 011-1h2a1 1 0 011 1v4a1 1 0 001 1m-6 0h6"
                    ></path>
                  </svg>
                  {{ t("docs.backToHome", "Back to Home") }}
                </router-link>
                <router-link
                  to="/native"
                  class="flex items-center gap-2 px-3 py-2 text-xs font-semibold text-sa-muted hover:text-sa-text rounded-lg hover:bg-sa-dark transition-all duration-200"
                >
                  <svg
                    aria-hidden="true"
                    class="w-3.5 h-3.5"
                    fill="none"
                    stroke="currentColor"
                    viewBox="0 0 24 24"
                  >
                    <path
                      stroke-linecap="round"
                      stroke-linejoin="round"
                      stroke-width="2"
                      d="M13 10V3L4 14h7v7l9-11h-7z"
                    ></path>
                  </svg>
                  {{ t("nav.native", "Native Accounts") }}
                </router-link>
              </div>
            </div>
          </div>
        </aside>

        <div class="flex-1 min-w-0">
          <div
            class="md:pl-9 md:border-l border-sa-border py-2 min-h-[600px]"
            :class="{ 'prose prose-slate max-w-none': !illustrations[activeDoc] }"
          >
            <component v-if="illustrations[activeDoc]" :is="illustrations[activeDoc]" />
            <div v-else-if="isLoading" class="space-y-4">
              <div class="skeleton h-8 w-3/4"></div>
              <div class="skeleton h-4 w-full"></div>
              <div class="skeleton h-4 w-5/6"></div>
              <div class="skeleton h-4 w-4/5"></div>
              <div class="skeleton h-4 w-full mt-4"></div>
              <div class="skeleton h-4 w-2/3"></div>
              <div class="skeleton h-32 w-full mt-6"></div>
              <div class="skeleton h-4 w-5/6 mt-4"></div>
              <div class="skeleton h-4 w-full"></div>
              <div class="skeleton h-4 w-3/4"></div>
            </div>
            <transition
              v-else
              name="fade-in-up"
              mode="out-in"
            >
              <div :key="`${activeDoc}:${locale}`">
                <div
                  ref="contentRoot"
                  v-html="compiledMarkdown"
                  class="markdown-body"
                ></div>
              </div>
            </transition>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { computed, defineAsyncComponent, nextTick, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import "highlight.js/styles/github-dark.css";
import {
  DEFAULT_DOC_KEY,
  getDocsForLocale,
  loadDocContent,
} from "@/features/docs/registry";
import { sanitizeRenderedHtml } from "@/features/docs/rendering";
import { useI18n } from "@/i18n";

const illustrations = {
  publications: defineAsyncComponent(() => import("@/features/docs/PublicationShelf.vue")),
  compare: defineAsyncComponent(() => import("@/features/docs/WitnessComparison.vue")),
};
let docsRuntimePromise;
let mermaidRuntimePromise;
let renderVersion = 0;

async function getMermaidRuntime() {
  if (!mermaidRuntimePromise) {
    mermaidRuntimePromise = (async () => {
      const mermaidModule = await import("mermaid");
      const mermaid = mermaidModule.default;
      mermaid.initialize({
        startOnLoad: false,
        theme: "base",
        securityLevel: "strict",
        themeVariables: {
          fontFamily: "system-ui, sans-serif",
          primaryColor: "#e4f7ef", primaryTextColor: "#073b31", primaryBorderColor: "#45947c",
          actorBkg: "#e4f7ef", actorBorder: "#45947c", actorTextColor: "#073b31",
          signalColor: "#007355", signalTextColor: "#133b32", lineColor: "#427469",
          edgeLabelBackground: "#f8fcfa",
        },
        sequence: { useMaxWidth: false, wrap: true, width: 148, actorMargin: 115, messageMargin: 39 },
        flowchart: { useMaxWidth: false, nodeSpacing: 26, rankSpacing: 55, padding: 12, wrappingWidth: 270 },
      });
      return mermaid;
    })();
  }
  return mermaidRuntimePromise;
}

async function getDocsRuntime() {
  if (!docsRuntimePromise) {
    docsRuntimePromise = (async () => {
      const markedModule = await import("marked");
      const markedHighlightModule = await import("marked-highlight");
      const hljsModule = await import("highlight.js/lib/core");
      const bashModule = await import("highlight.js/lib/languages/bash");
      const javascriptModule =
        await import("highlight.js/lib/languages/javascript");
      const csharpModule = await import("highlight.js/lib/languages/csharp");
      const { Marked } = markedModule;
      const { markedHighlight } = markedHighlightModule;
      const hljs = hljsModule.default;

      hljs.registerLanguage("bash", bashModule.default);
      hljs.registerLanguage("shell", bashModule.default);
      hljs.registerLanguage("javascript", javascriptModule.default);
      hljs.registerLanguage("js", javascriptModule.default);
      hljs.registerLanguage("csharp", csharpModule.default);
      hljs.registerLanguage("cs", csharpModule.default);

      const marked = new Marked(
        markedHighlight({
          langPrefix: "hljs language-",
          highlight(code, lang) {
            if (lang === "mermaid") {
              return code;
            }
            const language = hljs.getLanguage(lang) ? lang : "plaintext";
            return hljs.highlight(code, { language }).value;
          },
        }),
      );

      const renderer = new marked.Renderer();
      const originalTable = renderer.table;
      renderer.table = function (token) {
        const label = t("docs.tableRegion");
        return `<div class="doc-table" role="region" aria-label="${label}" tabindex="0">${originalTable.call(this, token)}</div>`;
      };
      const originalCode = renderer.code.bind(renderer);
      renderer.code = (token) => {
        if (token.lang === "mermaid") {
          const id = `mermaid-${Date.now()}-${Math.floor(Math.random() * 10000)}`;
          return `<div class="mermaid-container" role="region" aria-label="${t("docs.diagramRegion")}" tabindex="0" id="${id}" data-mermaid-code="${encodeURIComponent(token.text)}">${t("docs.loadingDiagram", "Loading diagram...")}</div>`;
        }
        return originalCode(token);
      };
      marked.use({ renderer });

      return { marked };
    })();
  }

  return docsRuntimePromise;
}

const { locale, t } = useI18n();
const route = useRoute();
const router = useRouter();
const docs = computed(() => getDocsForLocale(locale.value));
const compiledMarkdown = ref("");
const contentRoot = ref(null);
const isLoading = ref(true);
const searchQuery = ref("");

const filteredDocKeys = computed(() => {
  const query = searchQuery.value.toLowerCase().trim();
  if (!query) return [];
  return Object.keys(docs.value).filter((key) => {
    const doc = docs.value[key];
    return (
      doc?.title?.toLowerCase().includes(query) ||
      key.toLowerCase().includes(query)
    );
  });
});

const chaptersOpen = ref(false);

function selectDoc(key) {
  chaptersOpen.value = false;
  activeDoc.value = key;
  searchQuery.value = "";
  scrollToTop();
}

function scrollToTop() {
  window.scrollTo({ top: 0, behavior: "smooth" });
}

function resolveDocKey(candidate, availableDocs = docs.value) {
  if (
    typeof candidate === "string" &&
    Object.prototype.hasOwnProperty.call(availableDocs, candidate)
  ) {
    return candidate;
  }
  return DEFAULT_DOC_KEY;
}

const activeDoc = ref(resolveDocKey(route.query.doc));

async function renderMermaidDiagrams() {
  const containers =
    contentRoot.value?.querySelectorAll(".mermaid-container") || [];
  if (containers.length === 0) return;

  const mermaid = await getMermaidRuntime();
  for (const container of containers) {
    if (container.dataset.mermaidRendered === "true") continue;
    try {
      const rawCode = decodeURIComponent(
        container.getAttribute("data-mermaid-code"),
      );
      const { svg } = await mermaid.render(`${container.id}-svg`, rawCode);
      container.innerHTML = svg;
      container.dataset.mermaidRendered = "true";
    } catch (err) {
      if (import.meta.env.DEV)
        console.error("[DocsView] Mermaid render failed:", err?.message);
      const pre = document.createElement("pre");
      pre.className = "text-sa-error-light text-xs overflow-auto";
      pre.textContent = t(
        "docs.diagramRenderFailed",
        "Failed to render diagram.",
      );
      container.replaceChildren(pre);
    }
  }
}

const renderMarkdown = async (key) => {
  const currentRender = ++renderVersion;
  if (illustrations[key]) {
    isLoading.value = false;
    compiledMarkdown.value = "";
    return;
  }
  isLoading.value = true;
  try {
    const { marked } = await getDocsRuntime();
    const rawContent = await loadDocContent(key, locale.value);
    if (currentRender !== renderVersion) return;
    const rendered = await marked.parse(rawContent);
    if (currentRender !== renderVersion) return;
    compiledMarkdown.value = sanitizeRenderedHtml(rendered);
    isLoading.value = false;
    await nextTick();
    if (currentRender !== renderVersion) return;
    await renderMermaidDiagrams();
  } catch (err) {
    if (import.meta.env.DEV)
      console.error("[DocsView] Markdown render failed:", err?.message);
    if (currentRender === renderVersion) {
      compiledMarkdown.value = `<p class="text-sa-error-light">${t("docs.failedToLoad", "Documentation failed to load.")}</p>`;
    }
  } finally {
    if (currentRender === renderVersion) {
      isLoading.value = false;
    }
  }
};

watch(
  () => [activeDoc.value, locale.value],
  ([newKey]) => {
    void renderMarkdown(newKey);
  },
  { immediate: true },
);

watch(
  () => [route.query.doc, locale.value],
  ([docKey]) => {
    const nextKey = resolveDocKey(docKey);
    if (activeDoc.value !== nextKey) {
      activeDoc.value = nextKey;
    }
  },
  { immediate: true },
);

watch(activeDoc, (value) => {
  if (route.query.doc === value) return;
  void router.replace({
    query: {
      ...route.query,
      doc: value,
    },
  });
});
</script>

<style>
.sa-docs { --sa-orange-rgb: 0, 102, 79; }
.chapter-tools { display: grid; align-items: start; grid-template-columns: auto minmax(0, 1fr); gap: .55rem; }
@media (min-width: 48rem) { .chapter-tools { display: block; } }
.sa-docs .chapter-toggle { min-height: 2.9rem; padding: .6rem .7rem; font-size: .88rem; background: var(--sa-mint); color: var(--sa-jade); text-align: left; border-radius: .5rem; font-weight: 600; }
.chapter-toggle span { float: right; margin-left: .4rem; font-size: 1.25rem; line-height: 1; }
.chapter-tools input { min-height: 2.8rem; background: white; border-color: var(--sa-line); }
#doc-chapters nav button { min-height: 2.75rem; font-size: .95rem; }
#doc-chapters nav button[aria-current] { background: #e0f8ea; color: #00412c; border-color: #00ad63; }
.markdown-body { overflow-wrap: anywhere; font-family: var(--sa-font); }
.markdown-body pre { overflow-wrap: normal; }
/* ── Typography ── */
.markdown-body h1 {
  font-weight: 700;
  margin-bottom: 1.5rem;
  font-family: inherit;
  color: var(--sa-ink);
  font-size: clamp(1.75rem, 3.1vw, 2.7rem);
  letter-spacing: -.035em;
  line-height: 1.2;
}
.markdown-body h2 {
  color: theme("colors.sa.text");
  border-bottom: 1px solid rgba(var(--sa-orange-rgb), 0.15);
  padding-bottom: 0.75rem;
  margin-top: 3rem;
  margin-bottom: 1.25rem;
  font-weight: 700;
  font-size: 1.5rem;
  font-family: inherit;
  letter-spacing: 0;
}
.markdown-body h3 {
  color: theme("colors.sa.text");
  margin-top: 2.25rem;
  margin-bottom: 0.75rem;
  font-weight: 600;
  font-size: 1.25rem;
  font-family: inherit;
}
.markdown-body h4 {
  color: theme("colors.sa.text");
  margin-top: 1.75rem;
  margin-bottom: 0.5rem;
  font-weight: 600;
  font-size: 1.05rem;
  font-family: inherit;
}
.markdown-body p:not(svg *) {
  line-height: 1.75;
  color: var(--sa-body);
  margin-bottom: 1.25rem;
  font-size: 1rem;
  max-width: 720px;
}
.markdown-body strong {
  color: theme("colors.sa.text");
  font-weight: 700;
}

/* ── Lists ── */
.markdown-body ul {
  list-style-type: disc;
  padding-left: 1.5rem;
  color: var(--sa-body);
  margin-bottom: 1.5rem;
}
.markdown-body ol {
  list-style-type: decimal;
  padding-left: 1.5rem;
  color: var(--sa-body);
  margin-bottom: 1.5rem;
}
.markdown-body li {
  margin-bottom: 0.5rem;
  line-height: 1.75;
}
.markdown-body li::marker {
  color: var(--sa-jade);
}

/* ── Links ── */
.markdown-body a {
  color: var(--sa-jade);
  text-decoration: none;
  border-bottom: 1px solid rgba(var(--sa-orange-rgb), 0.3);
  transition:
    color 0.2s ease,
    border-color 0.2s ease;
}
.markdown-body a:hover {
  color: theme("colors.sa.lightOrange");
  border-bottom-color: theme("colors.sa.lightOrange");
}

/* ── Code Blocks ── */
.markdown-body pre {
  background: #0d1117 !important;
  border-radius: 0.5rem;
  padding: 1.25rem;
  overflow-x: auto;
  border: 1px solid rgba(255, 255, 255, 0.08);
  margin: 1.5rem 0;
  position: relative;
}
.markdown-body pre code {
  font-family: "JetBrains Mono", "Fira Code", Consolas, monospace;
  font-size: 0.8125rem;
  line-height: 1.65;
  tab-size: 2;
}
.markdown-body code::before, .markdown-body code::after { content: none; }
.markdown-body code:not(pre code) {
  background-color: rgba(var(--sa-orange-rgb), 0.08);
  color: var(--sa-jade);
  padding-block: .1rem;
  border-radius: 0.25rem;
  font-size: .87em;
  font-weight: 500;
  font-family: "JetBrains Mono", "Fira Code", Consolas, monospace;
  box-decoration-break: clone;
}

/* ── Blockquotes / Callouts ── */
.markdown-body blockquote {
  border-left: 3px solid var(--sa-jade);
  background: rgba(var(--sa-orange-rgb), 0.04);
  padding: 1rem 1.25rem;
  margin: 1.5rem 0;
  border-radius: 0 0.5rem 0.5rem 0;
}
.markdown-body blockquote p {
  color: var(--sa-body);
  margin-bottom: 0;
  font-size: 0.95rem;
}
.markdown-body blockquote strong {
  color: var(--sa-jade);
}

/* ── Tables ── */
.markdown-body .doc-table {
  max-width: 100%;
  overflow-x: auto;
  overscroll-behavior-inline: contain;
  border: 1px solid var(--sa-line);
  border-radius: .55rem;
  margin-block: 1.5rem;
}
.markdown-body :is(.doc-table, .mermaid-container):focus-visible {
  outline: 2px solid var(--sa-jade);
  outline-offset: 3px;
}
.markdown-body .doc-table table {
  width: 100%;
  margin: 0;
  border-collapse: collapse;
}
.markdown-body .doc-table :is(th, td) {
  min-width: 8.25rem;
  vertical-align: top;
  line-height: 1.6;
}
.markdown-body .doc-table tbody tr:last-child td { border-bottom: 0; }
@media (max-width: 30rem) {
  .markdown-body .doc-table :is(th, td) {
    min-width: 7rem;
    padding-inline: .5rem;
  }
}
.markdown-body thead th {
  background: rgba(var(--sa-orange-rgb), 0.06);
  padding: 0.75rem 1rem;
  text-align: left;
  font-weight: 700;
  color: theme("colors.sa.text");
  font-size: .9rem;
  border-bottom: 1px solid rgba(15, 23, 42, 0.14);
}
.markdown-body tbody td {
  padding: 0.75rem 1rem;
  font-size: 0.875rem;
  color: var(--sa-body);
  border-bottom: 1px solid rgba(15, 23, 42, 0.08);
}
.markdown-body tbody tr:nth-child(even) {
  background: rgba(15, 23, 42, 0.02);
}
.markdown-body tbody tr:hover {
  background: rgba(var(--sa-orange-rgb), 0.04);
}

/* ── Horizontal Rules ── */
.markdown-body hr {
  border: none;
  height: 1px;
  background: linear-gradient(
    90deg,
    transparent,
    rgba(var(--sa-orange-rgb), 0.2),
    transparent
  );
  margin: 2.5rem 0;
}

/* ── Images ── */
.markdown-body img {
  max-width: 100%;
  border-radius: 0.5rem;
  border: 1px solid rgba(15, 23, 42, 0.12);
  margin: 1.5rem 0;
}

/* ── Mermaid Diagrams ── */
.markdown-body .mermaid-container {
  background: #f8fcfa;
  border: 1px solid var(--sa-line);
  border-radius: 0.5rem;
  padding: 1rem;
  margin: 1.5rem 0;
  overflow-x: auto;
  overscroll-behavior-inline: contain;
}
.markdown-body .mermaid-container svg {
  margin-inline: auto;
  max-width: none;
}
</style>
