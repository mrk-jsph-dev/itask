import { describe, expect, it } from 'vitest'

import { parseQuery, toQuery, type BoardState } from '@/features/boards/filters'
import { filterLink, queryOf, queryString } from '../links'

const state: BoardState = {
  view: 'list',
  filter: {
    labels: ['l1', 'l2'],
    assignees: ['none'],
    due: ['overdue', 'week'],
    priority: ['High', 'Urgent'],
    q: 'login bug',
    hideCompleted: true,
    blocked: 'yes',
  },
  sort: 'due',
  group: 'label',
  month: null,
  zoom: 'quarter',
  from: null,
}

describe('saved filter queries', () => {
  it('round-trips a board state through the stored query string', () => {
    const stored = queryString(toQuery(state))

    expect(parseQuery(queryOf(stored))).toEqual(state)
  })

  it('stores keys in a stable order without empty values', () => {
    expect(queryString({ sort: 'due', due: 'overdue', q: '' })).toBe('due=overdue&sort=due')
  })

  it('links board filters to their board and My work filters to My work', () => {
    expect(filterLink({ boardId: 'b1', query: 'view=list&due=overdue' })).toEqual({
      name: 'board',
      params: { boardId: 'b1' },
      query: { view: 'list', due: 'overdue' },
    })
    expect(filterLink({ boardId: null, query: 'priority=High' })).toEqual({
      name: 'my-work',
      query: { priority: 'High' },
    })
  })
})
