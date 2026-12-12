import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'

import WipBadge from '../components/WipBadge.vue'

const open = { completedAt: null }
const done = { completedAt: '2026-12-01T10:00:00Z' }

function badge(
  cards: { completedAt: string | null }[],
  wip: { max: number; mode: 'Warn' | 'Block' } | null,
) {
  return mount(WipBadge, { props: { cards, wip } }).get('[data-testid=wip-badge]')
}

describe('WipBadge', () => {
  it('shows the plain card count when the list has no limit', () => {
    const el = badge([open, done], null)

    expect(el.text()).toBe('2')
    expect(el.attributes('aria-label')).toBe('2 cards')
    expect(el.classes()).toContain('text-muted')
  })

  it('shows open cards against the limit, neutral while within it', () => {
    const el = badge([open, open, open], { max: 3, mode: 'Block' })

    expect(el.text()).toBe('3/3')
    expect(el.classes()).toContain('text-muted')
    expect(el.classes()).not.toContain('text-warn')
    expect(el.attributes('aria-label')).toBe('3 of 3 open cards')
    expect(el.attributes('title')).toBe('WIP limit 3 open cards (blocks)')
  })

  it('turns the warning colour when over the limit', () => {
    const el = badge([open, open, open, open], { max: 3, mode: 'Warn' })

    expect(el.text()).toBe('4/3')
    expect(el.classes()).toEqual(
      expect.arrayContaining(['text-warn', 'bg-warn-soft', 'font-semibold']),
    )
    expect(el.attributes('aria-label')).toBe('4 of 3 open cards, over the WIP limit')
  })

  it("doesn't count completed cards", () => {
    const el = badge([open, open, open, done, done], { max: 3, mode: 'Warn' })

    expect(el.text()).toBe('3/3')
    expect(el.classes()).not.toContain('text-warn')
  })
})
