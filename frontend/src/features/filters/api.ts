import { api } from '@/shared/api/http'

/** A saved view filter. Board fields are null for My work. */
export interface SavedFilter {
  id: string
  name: string
  boardId: string | null
  boardName: string | null
  boardEmoji: string | null
  /** The view's URL query string (no leading `?`). */
  query: string
  pinned: boolean
  pinnedAt: string | null
  createdAt: string
}

export interface SavedFilterInput {
  name: string
  boardId: string | null
  query: string
  pinned?: boolean
}

export const maxSavedFilters = 20
export const maxPinnedFilters = 5

export const filtersApi = {
  all: () => api.get<SavedFilter[]>('/me/filters'),
  create: (input: SavedFilterInput) => api.post<SavedFilter>('/me/filters', input),
  update: (id: string, changes: { name?: string; pinned?: boolean }) =>
    api.patch<SavedFilter>(`/me/filters/${id}`, changes),
  remove: (id: string) => api.del(`/me/filters/${id}`),
}
