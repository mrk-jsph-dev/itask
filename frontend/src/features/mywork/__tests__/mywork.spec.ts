import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { emptyFilter } from '@/features/boards/filters'
import { appSections } from '@/features/search/store'
import { myWorkApi, type WorkItem, type WorkSummary } from '../api'
import WorkRow from '../components/WorkRow.vue'
import { labelChoices, useMyWorkStore, workParams } from '../store'

const item = (id: string, extra: Partial<WorkItem> = {}): WorkItem => ({
  id,
  boardId: 'b1',
  boardName: 'Roadmap',
  boardEmoji: '🚀',
  key: `RM-${id}`,
  listId: 'l1',
  listName: 'In progress',
  title: `Card ${id}`,
  emoji: null,
  dueAt: null,
  priority: 'None',
  completedAt: null,
  labels: [],
  blocked: false,
  blockerCount: 0,
  ...extra,
})

const summary = (assigned: WorkItem[], nextCursor: string | null = null): WorkSummary => ({
  counts: {
    overdue: 0,
    week: 0,
    blocked: 0,
    assigned: assigned.length + (nextCursor ? 2 : 0),
    completed: 0,
  },
  sections: { assigned: { items: assigned, nextCursor } },
})

describe('my work', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('sends the board filter with label names and without assignees', () => {
    const params = workParams({
      ...emptyFilter(),
      labels: ['bug', 'ux'],
      assignees: ['u1'],
      due: ['overdue'],
      hideCompleted: true,
    })

    expect(params.get('labels')).toBe('bug,ux')
    expect(params.has('assignees')).toBe(false)
    expect(params.get('due')).toBe('overdue')
    expect(params.get('completed')).toBe('false')
  })

  it('offers each label name once across boards', () => {
    const red = { id: 'x1', name: 'Bug', color: '#E11D48', emoji: null }
    const otherBoard = { id: 'x2', name: 'bug', color: '#0F766E', emoji: null }
    const labels = labelChoices(
      summary([item('1', { labels: [red] }), item('2', { labels: [otherBoard] })]),
    )

    expect(labels).toEqual([{ ...red, id: 'bug' }])
  })

  it('loads sections in order and appends the next page of one section', async () => {
    vi.spyOn(myWorkApi, 'summary').mockResolvedValue(summary([item('1')], 'c1'))
    const page = vi
      .spyOn(myWorkApi, 'page')
      .mockResolvedValue({ items: [item('1'), item('2')], nextCursor: null })
    const store = useMyWorkStore()
    await store.load(emptyFilter())

    expect(store.sections.map((s) => s.section)).toEqual([
      'overdue',
      'week',
      'blocked',
      'assigned',
      'completed',
    ])
    await store.showMore('assigned')

    expect(page).toHaveBeenCalledWith('assigned', 'c1', expect.any(URLSearchParams))
    expect(store.summary!.sections.assigned!.items.map((i) => i.id)).toEqual(['1', '2'])
    expect(store.summary!.sections.assigned!.nextCursor).toBeNull()
  })

  it('shows the board and list under each card and links to the card', async () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        {
          path: '/boards/:boardId/cards/:cardId',
          name: 'card',
          component: { template: '<div />' },
        },
      ],
    })
    const wrapper = mount(WorkRow, {
      props: { item: item('7', { blocked: true, blockerCount: 2 }) },
      global: { plugins: [router] },
    })

    expect(wrapper.get('[data-testid=work-where]').text()).toContain('Roadmap · In progress · RM-7')
    expect(wrapper.get('a').attributes('href')).toBe('/boards/b1/cards/7')
    expect(wrapper.text()).toContain('🔒2')
  })

  it('puts My work and matching saved filters in the command palette', () => {
    const saved = [
      {
        id: 'f1',
        name: 'Urgent bugs',
        boardId: 'b1',
        boardName: 'Roadmap',
        boardEmoji: '🚀',
        query: 'priority=Urgent',
        pinned: false,
        pinnedAt: null,
        createdAt: '',
      },
    ]

    expect(appSections('', saved).map((s) => s.title)).toEqual(['Go to', 'Saved filters'])
    expect(appSections('urgent', saved)).toEqual([
      {
        title: 'Saved filters',
        items: [
          expect.objectContaining({
            title: 'Urgent bugs',
            subtitle: 'Saved filter · Roadmap',
            to: { name: 'board', params: { boardId: 'b1' }, query: { priority: 'Urgent' } },
          }),
        ],
      },
    ])
    expect(appSections('my w', [])[0]!.items[0]!.to).toEqual({ name: 'my-work' })
  })
})
