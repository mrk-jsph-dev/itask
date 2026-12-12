<script setup lang="ts">
import { computed } from 'vue'

import type { ListWip } from '../api'

const props = defineProps<{
  /** The list's active cards (archived cards are never in the list). */
  cards: { completedAt: string | null }[]
  wip: ListWip | null
}>()

/** Completed cards don't count against the limit. */
const open = computed(() => props.cards.filter((c) => !c.completedAt).length)
const over = computed(() => !!props.wip && open.value > props.wip.max)
const label = computed(() => {
  if (!props.wip) return `${props.cards.length} cards`
  const base = `${open.value} of ${props.wip.max} open cards`
  return over.value ? `${base}, over the WIP limit` : base
})
const title = computed(() =>
  props.wip
    ? `WIP limit ${props.wip.max} open cards (${props.wip.mode === 'Block' ? 'blocks' : 'warns'})`
    : undefined,
)
</script>

<template>
  <span
    class="text-[13px]"
    :class="over ? 'rounded-full bg-warn-soft px-1.5 font-semibold text-warn' : 'text-muted'"
    :title="title"
    :aria-label="label"
    data-testid="wip-badge"
    ><template v-if="wip">{{ open }}/{{ wip.max }}</template
    ><template v-else>{{ cards.length }}</template></span
  >
</template>
