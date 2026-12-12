import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import { ApiError } from '@/shared/api/http'
import { automationsApi, type Automation, type AutomationInput, type WipInput } from './api'
import { isWip } from './catalog'

/** A move a block-mode doorway refused, shown until the user dismisses it. */
export interface DoorwayRefusal {
  cardId: string
  listId: string
  index: number
  message: string
  rule: string
  unmet: string[]
  /** Set when a full WIP limit refused the card. */
  wip?: { open: number; max: number } | null
}

/** The doorway refusal inside an API error, or null for any other error. */
export function doorwayRefusal(
  e: unknown,
): Omit<DoorwayRefusal, 'cardId' | 'listId' | 'index'> | null {
  if (!(e instanceof ApiError) || e.status !== 409 || e.extensions.code !== 'doorway') return null
  const unmet = Array.isArray(e.extensions.unmet)
    ? e.extensions.unmet.filter((u): u is string => typeof u === 'string')
    : []
  const raw = e.extensions.wip as { open?: unknown; max?: unknown } | undefined
  const wip =
    raw && typeof raw.open === 'number' && typeof raw.max === 'number'
      ? { open: raw.open, max: raw.max }
      : null
  return { message: e.message, rule: String(e.extensions.rule ?? ''), unmet, wip }
}

/** Automations of the open board. Viewers only get its doorways. */
export const useAutomationsStore = defineStore('automations', () => {
  const boardId = ref<string | null>(null)
  const items = ref<Automation[] | null>(null)
  const refused = ref<DoorwayRefusal | null>(null)
  /** "Show me once": when it started and the last card the user changed since. */
  const recording = ref<{ since: string; cardId: string | null } | null>(null)

  const doorways = computed(() =>
    (items.value ?? []).filter((a) => a.kind === 'Doorway' && a.enabled && !a.problem),
  )

  /** Doorways shown by the list's 🚪 marker; WIP limits show as the column count instead. */
  function doorwaysFor(listId: string) {
    return doorways.value.filter((a) => a.listId === listId && !isWip(a))
  }

  /** The list's WIP-limit doorway (on or off), or undefined. */
  function wipFor(listId: string) {
    return (items.value ?? []).find((a) => a.listId === listId && isWip(a))
  }

  async function load(id: string) {
    if (boardId.value !== id) items.value = null
    boardId.value = id
    const loaded = await automationsApi.all(id)
    if (boardId.value === id) items.value = loaded
  }

  async function refresh() {
    if (boardId.value) await load(boardId.value)
  }

  function replace(saved: Automation) {
    const list = items.value ?? []
    items.value = list.some((a) => a.id === saved.id)
      ? list.map((a) => (a.id === saved.id ? saved : a))
      : [...list, saved]
  }

  async function create(input: AutomationInput) {
    const saved = await automationsApi.create(boardId.value!, input)
    replace(saved)
    return saved
  }

  async function update(id: string, input: AutomationInput) {
    const current = items.value?.find((a) => a.id === id)
    if (!current) return
    const { kind: _kind, ...rest } = input
    replace(await automationsApi.update(boardId.value!, id, rest, current.rowVersion))
  }

  async function toggle(id: string, enabled: boolean) {
    replace(await automationsApi.toggle(boardId.value!, id, enabled))
  }

  async function remove(id: string) {
    await automationsApi.remove(boardId.value!, id)
    items.value = (items.value ?? []).filter((a) => a.id !== id)
  }

  /** Sets (creates or updates) a list's WIP limit; Editors and Owners. */
  async function setWipLimit(listId: string, input: WipInput) {
    const saved = await automationsApi.setWipLimit(boardId.value!, listId, input)
    replace(saved)
    return saved
  }

  async function removeWipLimit(listId: string) {
    await automationsApi.removeWipLimit(boardId.value!, listId)
    items.value = (items.value ?? []).filter((a) => !(a.listId === listId && isWip(a)))
  }

  function startRecording() {
    recording.value = { since: new Date().toISOString(), cardId: null }
  }

  /** Notes a card the user changed while recording; the last one is the card the rule is drafted from. */
  function noteCard(cardId: string) {
    if (recording.value) recording.value = { ...recording.value, cardId }
  }

  /** Stops recording and drafts a rule from the steps; throws when the steps don't make one. */
  async function stopRecording() {
    const current = recording.value
    recording.value = null
    if (!current?.cardId) return null
    const draft = await automationsApi.fromRecording(boardId.value!, current.cardId, current.since)
    return {
      kind: 'Rule',
      name: draft.name,
      listId: null,
      direction: null,
      mode: null,
      trigger: draft.trigger,
      conditions: [],
      actions: draft.actions,
    } satisfies AutomationInput
  }

  function reset() {
    boardId.value = null
    items.value = null
    refused.value = null
    recording.value = null
  }

  return {
    boardId,
    items,
    doorways,
    refused,
    recording,
    doorwaysFor,
    wipFor,
    setWipLimit,
    removeWipLimit,
    startRecording,
    noteCard,
    stopRecording,
    load,
    refresh,
    create,
    update,
    toggle,
    remove,
    reset,
  }
})
