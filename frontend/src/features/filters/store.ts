import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import { filtersApi, type SavedFilter, type SavedFilterInput } from './api'

/** Pinned first (oldest pin first), then by name: the order the API returns. */
function sorted(items: SavedFilter[]): SavedFilter[] {
  return [...items].sort((a, b) => {
    if (a.pinned !== b.pinned) return a.pinned ? -1 : 1
    if (a.pinned && b.pinned) return (a.pinnedAt ?? '').localeCompare(b.pinnedAt ?? '')
    return a.name.localeCompare(b.name, undefined, { sensitivity: 'base' })
  })
}

/** The signed-in user's saved filters, loaded once per session for the sidebar and palette. */
export const useSavedFiltersStore = defineStore('savedFilters', () => {
  const items = ref<SavedFilter[] | null>(null)
  /** The manage sheet is open. */
  const managing = ref(false)
  let loading: Promise<void> | null = null

  const pinned = computed(() => (items.value ?? []).filter((f) => f.pinned))

  function load(force = false) {
    if (loading && !force) return loading
    loading = filtersApi
      .all()
      .then((all) => {
        items.value = sorted(all)
      })
      .catch((e: unknown) => {
        loading = null
        throw e
      })
    return loading
  }

  function put(saved: SavedFilter) {
    const rest = (items.value ?? []).filter((f) => f.id !== saved.id)
    items.value = sorted([...rest, saved])
  }

  async function save(input: SavedFilterInput) {
    const saved = await filtersApi.create(input)
    put(saved)
    return saved
  }

  async function rename(id: string, name: string) {
    put(await filtersApi.update(id, { name }))
  }

  async function setPinned(id: string, value: boolean) {
    put(await filtersApi.update(id, { pinned: value }))
  }

  async function remove(id: string) {
    await filtersApi.remove(id)
    items.value = (items.value ?? []).filter((f) => f.id !== id)
  }

  function reset() {
    items.value = null
    managing.value = false
    loading = null
  }

  return { items, pinned, managing, load, save, rename, setPinned, remove, reset }
})
