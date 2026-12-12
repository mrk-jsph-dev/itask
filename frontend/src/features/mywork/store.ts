import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import { toApiParams, type BoardFilter } from '@/features/boards/filters'
import type { Label } from '@/features/boards/api'
import { myWorkApi, workSections, type WorkPage, type WorkSection, type WorkSummary } from './api'

/** Query parameters for `GET /me/work`: the board filter model, labels as names, no assignees or sort. */
export function workParams(filter: BoardFilter): URLSearchParams {
  const params = toApiParams({ ...filter, assignees: [] }, 'position')
  return params
}

/** Distinct labels (by name, ignoring case) on the loaded cards, as filter choices whose id is the name. */
export function labelChoices(summary: WorkSummary | null): Label[] {
  const byName = new Map<string, Label>()
  for (const page of Object.values(summary?.sections ?? {})) {
    for (const item of page.items) {
      for (const label of item.labels) {
        const key = label.name.toLowerCase()
        if (!byName.has(key)) byName.set(key, { ...label, id: key })
      }
    }
  }
  return [...byName.values()].sort((a, b) => a.name.localeCompare(b.name))
}

/** My work: the first page of each section and its count, plus pages loaded with "Show more". */
export const useMyWorkStore = defineStore('mywork', () => {
  const summary = ref<WorkSummary | null>(null)
  const loading = ref(false)
  const failed = ref(false)
  const more = ref<WorkSection | null>(null)
  let params = new URLSearchParams()
  let request = 0

  const sections = computed(() =>
    workSections
      .filter((s) => summary.value?.counts[s] !== undefined)
      .map((s) => ({
        section: s,
        count: summary.value!.counts[s] ?? 0,
        page: summary.value!.sections[s] ?? ({ items: [], nextCursor: null } as WorkPage),
      })),
  )

  const total = computed(() => sections.value.reduce((sum, s) => sum + s.count, 0))

  async function load(filter: BoardFilter) {
    params = workParams(filter)
    const mine = ++request
    loading.value = true
    try {
      const result = await myWorkApi.summary(params)
      if (mine !== request) return
      summary.value = result
      failed.value = false
    } catch {
      if (mine === request) failed.value = true
    } finally {
      if (mine === request) loading.value = false
    }
  }

  async function showMore(section: WorkSection) {
    const current = summary.value?.sections[section]
    if (!current?.nextCursor || more.value) return
    more.value = section
    try {
      const next = await myWorkApi.page(section, current.nextCursor, params)
      const page = summary.value?.sections[section]
      if (page) {
        summary.value!.sections[section] = {
          items: [
            ...page.items,
            ...next.items.filter((i) => !page.items.some((p) => p.id === i.id)),
          ],
          nextCursor: next.nextCursor,
        }
      }
    } finally {
      more.value = null
    }
  }

  function reset() {
    summary.value = null
    failed.value = false
    request++
  }

  return { summary, loading, failed, more, sections, total, load, showMore, reset }
})
