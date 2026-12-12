<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

import { dueState, formatDue, priorityStyle } from '@/features/boards/cardOptions'
import type { WorkItem } from '../api'

const props = defineProps<{ item: WorkItem }>()

const due = computed(() =>
  props.item.dueAt ? dueState(props.item.dueAt, props.item.completedAt) : null,
)
const prio = computed(() =>
  props.item.priority === 'None' ? null : priorityStyle[props.item.priority],
)
</script>

<template>
  <li class="rounded-[14px] border border-line-soft transition-colors hover:bg-hover">
    <RouterLink
      :to="{ name: 'card', params: { boardId: item.boardId, cardId: item.id } }"
      class="flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2.5 text-ink no-underline"
      :aria-label="`${item.key} ${item.title}, ${item.boardName} · ${item.listName}`"
    >
      <div class="flex min-w-0 flex-[1_1_16rem] flex-col">
        <span
          class="flex min-w-0 items-center gap-1.5 font-semibold"
          :class="{ 'text-muted line-through': item.completedAt }"
        >
          <span v-if="item.emoji" aria-hidden="true">{{ item.emoji }}</span>
          <span class="truncate">{{ item.title }}</span>
        </span>
        <span class="truncate text-xs text-muted" data-testid="work-where">
          <span aria-hidden="true">{{ item.boardEmoji ?? '📋' }}</span>
          {{ item.boardName }} · {{ item.listName }} · {{ item.key }}
        </span>
      </div>
      <span class="flex flex-wrap items-center gap-1.5">
        <span
          v-if="item.blocked"
          class="inline-flex items-center gap-1 rounded-lg bg-danger-soft px-2 py-[3px] text-[12px] font-semibold text-danger"
          :title="`Blocked by ${item.blockerCount} ${item.blockerCount === 1 ? 'card' : 'cards'}`"
          ><span aria-hidden="true">🔒</span>{{ item.blockerCount }}</span
        >
        <span
          v-for="label in item.labels"
          :key="label.id"
          class="rounded-full px-2 py-0.5 text-xs font-semibold text-on-accent"
          :style="{ backgroundColor: label.color }"
          >{{ label.emoji }} {{ label.name }}</span
        >
        <span
          v-if="prio"
          class="rounded-full px-2 py-0.5 text-xs font-semibold"
          :style="{ color: prio.color, backgroundColor: prio.bg }"
          >{{ item.priority }}</span
        >
        <span
          v-if="item.dueAt"
          class="text-xs font-semibold tabular-nums"
          :class="due === 'overdue' ? 'text-danger' : due === 'soon' ? 'text-warn' : 'text-muted'"
          >📅 {{ formatDue(item.dueAt) }}</span
        >
      </span>
    </RouterLink>
  </li>
</template>
