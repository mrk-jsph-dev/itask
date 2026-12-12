<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, useId, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import PanelHeader from '@/shared/ui/PanelHeader.vue'
import SkeletonBlock from '@/shared/ui/SkeletonBlock.vue'
import { useAuthStore } from '@/features/auth/store'
import FilterPopover from '@/features/boards/components/FilterPopover.vue'
import {
  activeCount,
  emptyFilter,
  parseQuery,
  toQuery,
  type BoardFilter,
} from '@/features/boards/filters'
import SaveFilterButton from '@/features/filters/components/SaveFilterButton.vue'
import { sectionMeta } from '../api'
import WorkRow from '../components/WorkRow.vue'
import { labelChoices, useMyWorkStore } from '../store'

const auth = useAuthStore()
const route = useRoute()
const router = useRouter()
const store = useMyWorkStore()

/** My work keeps only the filter in the URL; sections fix the sort and grouping. */
const filter = computed<BoardFilter>(() => ({ ...parseQuery(route.query).filter, assignees: [] }))
const query = computed(() =>
  toQuery({
    view: null,
    filter: filter.value,
    sort: 'position',
    group: 'none',
    month: null,
    zoom: 'month',
    from: null,
  }),
)
const count = computed(() => activeCount(filter.value))
const labels = computed(() => {
  const loaded = labelChoices(store.summary)
  // Keep chosen labels visible even when no loaded card has them any more.
  const missing = filter.value.labels
    .filter((name) => !loaded.some((l) => l.id === name.toLowerCase()))
    .map((name) => ({ id: name, name, color: 'var(--color-muted)', emoji: null }))
  return [...loaded, ...missing]
})

function setFilter(next: BoardFilter) {
  void router.replace({
    query: toQuery({
      view: null,
      filter: { ...next, labels: next.labels.map((l) => l.toLowerCase()), assignees: [] },
      sort: 'position',
      group: 'none',
      month: null,
      zoom: 'month',
      from: null,
    }),
  })
}

watch(filter, (f) => void store.load(f), { immediate: true, deep: true })

/** Coming back to the tab refetches once; nothing polls while the page sits open. */
function onVisible() {
  if (document.visibilityState === 'visible') void store.load(filter.value)
}
onMounted(() => document.addEventListener('visibilitychange', onVisible))
onBeforeUnmount(() => {
  document.removeEventListener('visibilitychange', onVisible)
  store.reset()
})

const filterId = useId()
const filterOpen = ref(false)
const filterTrigger = useTemplateRef('filterTrigger')
function closeFilter(focus = false) {
  filterOpen.value = false
  if (focus) filterTrigger.value?.focus()
}
function onOutside(event: MouseEvent) {
  const target = event.target as Node
  if (filterOpen.value && !document.getElementById(filterId)?.contains(target)) closeFilter()
}
onMounted(() => document.addEventListener('click', onOutside))
onBeforeUnmount(() => document.removeEventListener('click', onOutside))
</script>

<template>
  <PanelHeader title="🎯 My work" :user="auth.user" />

  <div class="flex flex-col gap-5 px-5 pt-2 pb-7 md:px-7">
    <div class="flex flex-wrap items-center gap-2">
      <p class="mr-auto text-sm text-muted">
        Cards assigned to you on every board you're on.
        <span v-if="store.summary">{{ store.total }} in view.</span>
      </p>
      <div class="relative">
        <button
          ref="filterTrigger"
          type="button"
          class="ghost flex h-9 items-center gap-1.5 rounded-full border border-line px-3 text-[13px] font-semibold text-ink-soft"
          :class="count ? 'bg-accent-soft text-accent-strong' : ''"
          aria-haspopup="dialog"
          :aria-expanded="filterOpen"
          :aria-controls="filterId"
          :aria-label="count ? `Filter, ${count} active` : 'Filter'"
          @click.stop="filterOpen = !filterOpen"
        >
          Filter
          <span
            v-if="count"
            class="rounded-full bg-accent px-1.5 text-[11px] leading-[18px] font-semibold text-on-accent"
            aria-hidden="true"
            >{{ count }}</span
          >
        </button>
        <FilterPopover
          v-if="filterOpen"
          :id="filterId"
          :filter="filter"
          :labels="labels"
          :members="[]"
          @change="setFilter"
          @close="closeFilter(true)"
        />
      </div>
      <button
        v-if="count"
        type="button"
        class="ghost h-9 rounded-full px-3 text-[13px] font-semibold text-muted"
        @click="setFilter(emptyFilter())"
      >
        Clear
      </button>
      <SaveFilterButton :board-id="null" :query="query" />
    </div>

    <p
      v-if="store.failed"
      class="rounded-2xl bg-danger-soft px-4 py-3 text-sm text-danger"
      role="alert"
    >
      Couldn't load your work. Try again in a moment.
    </p>
    <div v-else-if="!store.summary" class="flex flex-col gap-3">
      <SkeletonBlock v-for="i in 4" :key="i" class="h-14 rounded-[14px]" />
    </div>
    <template v-else>
      <section
        v-for="(s, i) in store.sections"
        :key="s.section"
        class="fade-up flex flex-col gap-2"
        :style="{ '--i': i }"
        :aria-labelledby="`work-${s.section}`"
        :data-testid="`work-${s.section}`"
      >
        <h2 :id="`work-${s.section}`" class="flex items-center gap-2 px-1 text-base font-semibold">
          <span aria-hidden="true">{{ sectionMeta[s.section].icon }}</span>
          {{ sectionMeta[s.section].title }}
          <span class="text-[13px] font-normal text-muted">{{ s.count }}</span>
        </h2>
        <p v-if="s.count === 0" class="px-1 text-sm text-muted">
          {{ sectionMeta[s.section].empty }}
        </p>
        <ul v-else class="flex flex-col gap-1.5">
          <WorkRow v-for="item in s.page.items" :key="item.id" :item="item" />
        </ul>
        <button
          v-if="s.page.nextCursor"
          type="button"
          class="ghost w-fit rounded-full px-3 py-1 text-sm font-semibold text-accent-strong disabled:opacity-60"
          :disabled="store.more === s.section"
          @click="store.showMore(s.section)"
        >
          {{
            store.more === s.section ? 'Loading…' : `Show more (${s.count - s.page.items.length})`
          }}
        </button>
      </section>
    </template>
  </div>
</template>
