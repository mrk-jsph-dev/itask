<script setup lang="ts">
import { computed, nextTick, ref, useId, useTemplateRef } from 'vue'
import type { LocationQueryRaw } from 'vue-router'

import { online } from '@/shared/pwa/network'
import { toast } from '@/shared/ui/toast'
import { errorText } from '@/features/boards/store'
import { maxPinnedFilters, maxSavedFilters } from '../api'
import { queryString } from '../links'
import { useSavedFiltersStore } from '../store'

const props = defineProps<{
  /** The board whose view is filtered, or null for My work. */
  boardId: string | null
  /** The view's current URL query (filter, view, sort, group). */
  query: LocationQueryRaw
}>()

const store = useSavedFiltersStore()
const formId = useId()
const open = ref(false)
const name = ref('')
const pin = ref(false)
const busy = ref(false)
const error = ref<string | null>(null)
const input = useTemplateRef('input')

const full = computed(() => (store.items?.length ?? 0) >= maxSavedFilters)
const pinsFull = computed(() => store.pinned.length >= maxPinnedFilters)

async function start() {
  open.value = true
  name.value = ''
  pin.value = false
  error.value = null
  void store.load().catch(() => undefined)
  await nextTick()
  input.value?.focus()
}

async function submit() {
  const trimmed = name.value.trim()
  if (!trimmed) return
  busy.value = true
  error.value = null
  try {
    await store.save({
      name: trimmed,
      boardId: props.boardId,
      query: queryString(props.query),
      pinned: pin.value,
    })
    open.value = false
    toast(pin.value ? `Saved and pinned “${trimmed}”.` : `Saved “${trimmed}”.`)
  } catch (e) {
    error.value = errorText(e, "Couldn't save the filter.")
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="relative">
    <button
      type="button"
      class="ghost flex h-9 items-center gap-1.5 rounded-full border border-line px-3 text-[13px] font-semibold text-ink-soft disabled:opacity-50"
      aria-haspopup="dialog"
      :aria-expanded="open"
      :aria-controls="formId"
      :disabled="!online"
      @click.stop="open ? (open = false) : start()"
    >
      <span aria-hidden="true">💾</span> Save filter
    </button>
    <form
      v-if="open"
      :id="formId"
      role="dialog"
      aria-label="Save filter"
      class="pop absolute top-11 right-0 z-30 flex w-72 flex-col gap-3 rounded-[var(--radius-control)] border border-line-soft bg-panel p-3 text-sm shadow-pop"
      @submit.prevent="submit"
      @keydown.esc.stop="open = false"
    >
      <p v-if="full" class="text-ink-soft">
        You have {{ maxSavedFilters }} saved filters. Delete one first.
      </p>
      <template v-else>
        <label class="flex flex-col gap-1 font-semibold">
          Name
          <input
            ref="input"
            v-model="name"
            type="text"
            maxlength="60"
            required
            placeholder="e.g. My urgent bugs"
            class="h-9 rounded-[10px] border border-line bg-panel px-3 font-normal"
          />
        </label>
        <label class="flex items-center gap-2" :class="{ 'opacity-60': pinsFull }">
          <input v-model="pin" type="checkbox" :disabled="pinsFull" />
          Pin to the sidebar
          <span v-if="pinsFull" class="text-xs text-muted">({{ maxPinnedFilters }} pinned)</span>
        </label>
      </template>
      <p v-if="error" class="text-danger" role="alert">{{ error }}</p>
      <div class="flex justify-end gap-2">
        <button
          type="button"
          class="ghost h-9 rounded-full px-4 font-semibold"
          @click="open = false"
        >
          Cancel
        </button>
        <button
          v-if="!full"
          type="submit"
          class="press h-9 rounded-full bg-accent px-4 font-semibold text-on-accent disabled:opacity-60"
          :disabled="busy || !name.trim()"
        >
          Save
        </button>
      </div>
    </form>
  </div>
</template>
