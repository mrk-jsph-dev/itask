import type { LocationQueryRaw, RouteLocationRaw } from 'vue-router'

import type { SavedFilter } from './api'

/** A route query as the query string a saved filter stores (keys sorted, empty values dropped). */
export function queryString(query: LocationQueryRaw): string {
  const params = new URLSearchParams()
  for (const key of Object.keys(query).sort()) {
    const value = query[key]
    if (typeof value === 'string' && value !== '') params.set(key, value)
  }
  return params.toString()
}

/** The route query a saved query string stands for. */
export function queryOf(text: string): Record<string, string> {
  return Object.fromEntries(new URLSearchParams(text))
}

/** Where opening a saved filter goes: its board view, or My work. */
export function filterLink(filter: Pick<SavedFilter, 'boardId' | 'query'>): RouteLocationRaw {
  const query = queryOf(filter.query)
  return filter.boardId
    ? { name: 'board', params: { boardId: filter.boardId }, query }
    : { name: 'my-work', query }
}

/** Emoji shown for a saved filter in lists. */
export const filterIcon = (filter: Pick<SavedFilter, 'boardId' | 'boardEmoji'>) =>
  filter.boardId ? (filter.boardEmoji ?? '📋') : '🎯'
