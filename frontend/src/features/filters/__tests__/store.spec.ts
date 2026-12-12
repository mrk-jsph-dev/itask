import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { filtersApi, type SavedFilter } from '../api'
import SaveFilterButton from '../components/SaveFilterButton.vue'
import { useSavedFiltersStore } from '../store'

let pins = 0
const filter = (name: string, extra: Partial<SavedFilter> = {}): SavedFilter => ({
  id: name.toLowerCase(),
  name,
  boardId: null,
  boardName: null,
  boardEmoji: null,
  query: '',
  pinned: false,
  pinnedAt: null,
  createdAt: '2026-12-01T00:00:00Z',
  ...extra,
})
const pinned = (name: string) =>
  filter(name, { pinned: true, pinnedAt: `2026-12-01T00:00:0${pins++}Z` })

describe('saved filters store', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    pins = 0
  })

  it('keeps pinned filters first in pin order, then the rest by name', async () => {
    vi.spyOn(filtersApi, 'all').mockResolvedValue([
      filter('beta'),
      pinned('Second'),
      filter('Alpha'),
    ])
    const store = useSavedFiltersStore()
    await store.load()

    vi.spyOn(filtersApi, 'update').mockResolvedValue(pinned('Alpha'))
    await store.setPinned('alpha', true)

    expect(store.items!.map((f) => f.name)).toEqual(['Second', 'Alpha', 'beta'])
    expect(store.pinned.map((f) => f.name)).toEqual(['Second', 'Alpha'])
  })

  it('saves with the query string and the board, and removes', async () => {
    vi.spyOn(filtersApi, 'all').mockResolvedValue([])
    const create = vi
      .spyOn(filtersApi, 'create')
      .mockResolvedValue(filter('Hot', { boardId: 'b1', query: 'due=overdue&view=list' }))
    vi.spyOn(filtersApi, 'remove').mockResolvedValue(undefined)
    const store = useSavedFiltersStore()
    await store.load()

    await store.save({ name: 'Hot', boardId: 'b1', query: 'due=overdue&view=list' })
    expect(create).toHaveBeenCalledWith({
      name: 'Hot',
      boardId: 'b1',
      query: 'due=overdue&view=list',
    })
    expect(store.items).toHaveLength(1)
    await store.remove('hot')
    expect(store.items).toEqual([])
  })

  it('the save form sends the current view query and offers no pin once 5 are pinned', async () => {
    vi.spyOn(filtersApi, 'all').mockResolvedValue(['A', 'B', 'C', 'D', 'E'].map(pinned))
    const create = vi.spyOn(filtersApi, 'create').mockResolvedValue(filter('Mine'))
    const store = useSavedFiltersStore()
    await store.load()
    const wrapper = mount(SaveFilterButton, {
      props: { boardId: 'b1', query: { view: 'list', due: 'overdue', q: '' } },
      attachTo: document.body,
    })

    await wrapper.get('button').trigger('click')
    await flushPromises()
    const pin = wrapper.get('input[type=checkbox]')
    expect(pin.attributes('disabled')).toBeDefined()
    expect(wrapper.text()).toContain('(5 pinned)')
    await wrapper.get('input[type=text]').setValue('Mine')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(create).toHaveBeenCalledWith({
      name: 'Mine',
      boardId: 'b1',
      query: 'due=overdue&view=list',
      pinned: false,
    })
    wrapper.unmount()
  })
})
