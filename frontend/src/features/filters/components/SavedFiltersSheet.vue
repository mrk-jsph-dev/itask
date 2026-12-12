<script setup lang="ts">
import { ref } from 'vue'
import { RouterLink } from 'vue-router'

import SideSheet from '@/shared/ui/SideSheet.vue'
import { toast, toastWithUndo } from '@/shared/ui/toast'
import { errorText } from '@/features/boards/store'
import { maxPinnedFilters, maxSavedFilters, type SavedFilter } from '../api'
import { filterIcon, filterLink } from '../links'
import { useSavedFiltersStore } from '../store'

const emit = defineEmits<{ close: [] }>()

const store = useSavedFiltersStore()
void store.load(true).catch(() => toast("Couldn't load your saved filters.", 'error'))

/** The filter being renamed and its draft name. */
const renaming = ref<{ id: string; name: string } | null>(null)
/** Hidden while their delete waits out the Undo window. */
const hidden = ref(new Set<string>())

async function rename() {
  const current = renaming.value
  if (!current?.name.trim()) return
  try {
    await store.rename(current.id, current.name.trim())
    renaming.value = null
  } catch (e) {
    toast(errorText(e, "Couldn't rename the filter."), 'error')
  }
}

async function togglePin(f: SavedFilter) {
  try {
    await store.setPinned(f.id, !f.pinned)
  } catch (e) {
    toast(errorText(e, "Couldn't change the pin."), 'error')
  }
}

function remove(f: SavedFilter) {
  hidden.value = new Set([...hidden.value, f.id])
  let undone = false
  toastWithUndo(`Deleted “${f.name}”.`, () => {
    undone = true
    hidden.value = new Set([...hidden.value].filter((id) => id !== f.id))
  })
  setTimeout(() => {
    if (undone) return
    store.remove(f.id).catch((e: unknown) => {
      hidden.value = new Set([...hidden.value].filter((id) => id !== f.id))
      toast(errorText(e, "Couldn't delete the filter."), 'error')
    })
  }, 5000)
}
</script>

<template>
  <SideSheet title="💾 Saved filters" @close="emit('close')">
    <p class="text-sm text-muted">
      Save a filter from any board view or My work with “Save filter”. Up to
      {{ maxSavedFilters }} filters, {{ maxPinnedFilters }} pinned to the sidebar.
    </p>
    <p v-if="store.items === null" class="text-sm text-muted">Loading…</p>
    <p v-else-if="store.items.length === 0" class="text-sm text-muted">🌱 No saved filters yet.</p>
    <ul v-else class="flex flex-col gap-2" aria-label="Saved filters">
      <li
        v-for="f in store.items.filter((i) => !hidden.has(i.id))"
        :key="f.id"
        class="flex flex-col gap-2 rounded-[16px] border border-line-soft p-3"
      >
        <form
          v-if="renaming?.id === f.id"
          class="flex gap-2"
          @submit.prevent="rename"
          @keydown.esc.stop="renaming = null"
        >
          <input
            v-model="renaming.name"
            type="text"
            maxlength="60"
            class="h-9 min-w-0 flex-1 rounded-[10px] border border-line bg-panel px-3 text-sm"
            :aria-label="`New name for ${f.name}`"
          />
          <button
            type="submit"
            class="press h-9 rounded-full bg-accent px-3 text-sm font-semibold text-on-accent"
          >
            Save
          </button>
        </form>
        <div v-else class="flex items-center gap-2">
          <span aria-hidden="true">{{ filterIcon(f) }}</span>
          <RouterLink
            :to="filterLink(f)"
            class="min-w-0 flex-1 truncate font-semibold text-ink no-underline hover:underline"
            @click="emit('close')"
            >{{ f.name }}</RouterLink
          >
          <span class="truncate text-xs text-muted">{{ f.boardName ?? 'My work' }}</span>
        </div>
        <div class="flex flex-wrap items-center gap-2 text-xs">
          <button
            type="button"
            class="ghost rounded-full px-2 py-0.5 font-semibold disabled:opacity-50"
            :aria-pressed="f.pinned"
            :aria-label="f.pinned ? `Unpin ${f.name}` : `Pin ${f.name}`"
            :disabled="!f.pinned && store.pinned.length >= maxPinnedFilters"
            @click="togglePin(f)"
          >
            {{ f.pinned ? '📌 Pinned' : 'Pin' }}
          </button>
          <button
            type="button"
            class="ghost rounded-full px-2 py-0.5 font-semibold"
            :aria-label="`Rename ${f.name}`"
            @click="renaming = { id: f.id, name: f.name }"
          >
            Rename
          </button>
          <button
            type="button"
            class="ghost ml-auto rounded-full px-2 py-0.5 font-semibold text-danger"
            :aria-label="`Delete ${f.name}`"
            @click="remove(f)"
          >
            Delete
          </button>
        </div>
      </li>
    </ul>
  </SideSheet>
</template>
