<script setup lang="ts">
import { ref, useId } from 'vue'

import type { WipInput } from '../api'

const props = defineProps<{
  /** Lists to choose from (Automations sheet); omitted when the form belongs to one list. */
  lists?: { id: string; name: string; emoji?: string | null }[]
  listId: string | null
  initial: WipInput | null
  busy?: boolean
}>()
const emit = defineEmits<{
  save: [listId: string, input: WipInput]
  remove: [listId: string]
  cancel: []
}>()

const id = useId()
const listId = ref(props.listId ?? props.lists?.[0]?.id ?? null)
const max = ref<number | ''>(props.initial?.max ?? 3)
const mode = ref<WipInput['mode']>(props.initial?.mode ?? 'Warn')

const valid = () =>
  !!listId.value && typeof max.value === 'number' && max.value >= 1 && max.value <= 999

function submit() {
  if (!valid()) return
  emit('save', listId.value!, { max: Number(max.value), mode: mode.value })
}
</script>

<template>
  <form
    class="fade-in flex flex-col gap-3 rounded-[18px] border border-line bg-panel p-3 text-sm"
    aria-label="WIP limit"
    @submit.prevent="submit"
    @keydown.esc.stop="emit('cancel')"
  >
    <label v-if="lists" class="flex flex-col gap-1 font-semibold">
      List
      <select
        v-model="listId"
        class="h-9 rounded-[10px] border border-line bg-panel px-2.5 font-normal"
      >
        <option v-for="l in lists" :key="l.id" :value="l.id">
          {{ l.emoji ? `${l.emoji} ` : '' }}{{ l.name }}
        </option>
      </select>
    </label>
    <label class="flex items-center justify-between gap-3 font-semibold">
      Max open cards
      <input
        v-model.number="max"
        type="number"
        min="1"
        max="999"
        required
        class="h-9 w-24 rounded-[10px] border border-line bg-panel px-3 font-normal"
      />
    </label>
    <fieldset class="flex flex-col gap-1.5">
      <legend class="mb-1 font-semibold">When it's full</legend>
      <label class="flex items-start gap-2">
        <input v-model="mode" type="radio" :name="`wip-mode-${id}`" value="Warn" class="mt-1" />
        <span>⚠️ Warn: cards still come in; the count turns orange.</span>
      </label>
      <label class="flex items-start gap-2">
        <input v-model="mode" type="radio" :name="`wip-mode-${id}`" value="Block" class="mt-1" />
        <span>⛔ Block: new and moved cards are refused (owners can move anyway).</span>
      </label>
    </fieldset>
    <p class="text-xs text-muted">Completed and archived cards don't count.</p>
    <div class="flex flex-wrap items-center justify-end gap-2">
      <button
        v-if="initial && listId"
        type="button"
        class="ghost mr-auto h-9 rounded-full px-3 font-semibold text-danger"
        :disabled="busy"
        @click="emit('remove', listId)"
      >
        Remove limit
      </button>
      <button
        type="button"
        class="ghost h-9 rounded-full px-4 font-semibold"
        @click="emit('cancel')"
      >
        Cancel
      </button>
      <button
        type="submit"
        class="press h-9 rounded-full bg-accent px-4 font-semibold text-on-accent disabled:opacity-60"
        :disabled="busy || !valid()"
      >
        Save
      </button>
    </div>
  </form>
</template>
