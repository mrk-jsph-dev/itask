import { api } from '@/shared/api/http'
import type { CardPriority, Label } from '@/features/boards/api'

export type WorkSection = 'overdue' | 'week' | 'blocked' | 'assigned' | 'completed'

export const workSections: readonly WorkSection[] = [
  'overdue',
  'week',
  'blocked',
  'assigned',
  'completed',
]

export const sectionMeta: Record<WorkSection, { title: string; icon: string; empty: string }> = {
  overdue: { title: 'Overdue', icon: '⏰', empty: 'Nothing overdue.' },
  week: { title: 'Due this week', icon: '📅', empty: 'Nothing else due this week.' },
  blocked: { title: 'Blocked', icon: '🔒', empty: 'Nothing waiting on other cards.' },
  assigned: { title: 'Assigned to me', icon: '🙋', empty: 'No other open cards.' },
  completed: {
    title: 'Recently completed',
    icon: '✅',
    empty: 'Nothing completed in the last 14 days.',
  },
}

/** One of my cards, with where it lives. */
export interface WorkItem {
  id: string
  boardId: string
  boardName: string
  boardEmoji: string | null
  key: string
  listId: string
  listName: string
  title: string
  emoji: string | null
  dueAt: string | null
  priority: CardPriority
  completedAt: string | null
  labels: Label[]
  blocked: boolean
  blockerCount: number
}

export interface WorkPage {
  items: WorkItem[]
  nextCursor: string | null
}

export interface WorkSummary {
  counts: Partial<Record<WorkSection, number>>
  sections: Partial<Record<WorkSection, WorkPage>>
}

export const myWorkApi = {
  summary: (params: URLSearchParams) => api.get<WorkSummary>(`/me/work?${params}`),
  page: (section: WorkSection, cursor: string, params: URLSearchParams) => {
    const query = new URLSearchParams(params)
    query.set('section', section)
    query.set('cursor', cursor)
    query.set('limit', '20')
    return api.get<WorkPage>(`/me/work?${query}`)
  },
}
