import { test, expect, type Page } from '@playwright/test'

const me = {
  id: 'u1',
  email: 'ada@example.com',
  displayName: 'Ada Lovelace',
  avatarColor: '#1D5BF5',
  timeZone: 'UTC',
  isPlatformAdmin: false,
  isDemo: false,
  hasPassword: true,
  createdAt: '2026-11-18T00:00:00Z',
}

const board = {
  id: 'b1',
  name: 'Roadmap',
  emoji: '🚀',
  description: null,
  color: '#1D5BF5',
  role: 'Owner',
  isStarred: false,
  memberCount: 1,
  archivedAt: null,
}

const item = (id: string, title: string, extra: Record<string, unknown> = {}) => ({
  id,
  boardId: 'b1',
  boardName: 'Roadmap',
  boardEmoji: '🚀',
  key: `RM-${id}`,
  listId: 'l1',
  listName: 'In progress',
  title,
  emoji: null,
  dueAt: null,
  priority: 'None',
  completedAt: null,
  labels: [],
  blocked: false,
  blockerCount: 0,
  ...extra,
})

const late = item('1', 'Fix the login page', {
  dueAt: new Date(Date.now() - 2 * 864e5).toISOString(),
  priority: 'High',
})
const waiting = item('2', 'Ship release notes', { blocked: true, blockerCount: 1 })
const later = item('3', 'Plan Q1')

async function mockApi(page: Page) {
  const calls = { work: [] as string[], saved: null as unknown }
  const filters: Record<string, unknown>[] = []
  await page.route(
    (url) => url.pathname.startsWith('/api/'),
    async (route) => {
      const request = route.request()
      const url = new URL(request.url())
      const method = request.method()

      if (url.pathname === '/api/me') return route.fulfill({ json: me })
      if (url.pathname === '/api/boards') return route.fulfill({ json: [board] })
      if (url.pathname === '/api/me/due-soon')
        return route.fulfill({ json: { dueThisWeek: 0, overdue: 0, items: [] } })
      if (url.pathname === '/api/me/work') {
        calls.work.push(url.search)
        const overdueOnly = url.searchParams.get('due') === 'overdue'
        return route.fulfill({
          json: {
            counts: {
              overdue: 1,
              week: 0,
              blocked: overdueOnly ? 0 : 1,
              assigned: overdueOnly ? 0 : 1,
              completed: 0,
            },
            sections: {
              overdue: { items: [late], nextCursor: null },
              blocked: { items: overdueOnly ? [] : [waiting], nextCursor: null },
              assigned: { items: overdueOnly ? [] : [later], nextCursor: null },
            },
          },
        })
      }
      if (url.pathname === '/api/me/filters' && method === 'GET')
        return route.fulfill({ json: filters })
      if (url.pathname === '/api/me/filters' && method === 'POST') {
        const body = request.postDataJSON() as {
          name: string
          boardId: string | null
          query: string
          pinned: boolean
        }
        calls.saved = body
        const saved = {
          id: `f${filters.length + 1}`,
          ...body,
          boardName: null,
          boardEmoji: null,
          pinnedAt: body.pinned ? new Date().toISOString() : null,
          createdAt: new Date().toISOString(),
        }
        filters.push(saved)
        return route.fulfill({ status: 201, json: saved })
      }
      return route.fulfill({ status: 404 })
    },
  )
  return calls
}

test('my work shows sections across boards, filters, and a pinned saved filter reopens it', async ({
  page,
}) => {
  const calls = await mockApi(page)
  await page.goto('/')

  await page.getByRole('link', { name: 'My work' }).click()
  await expect(page).toHaveURL(/\/my-work$/)
  const overdue = page.getByTestId('work-overdue')
  await expect(overdue).toContainText('Fix the login page')
  await expect(overdue).toContainText('Roadmap · In progress · RM-1')
  await expect(page.getByTestId('work-blocked')).toContainText('Ship release notes')
  await expect(page.getByTestId('work-week')).toContainText('Nothing else due this week.')

  await page.getByRole('button', { name: 'Filter', exact: true }).click()
  await page.getByRole('button', { name: 'Overdue', pressed: false }).click()
  await expect(page).toHaveURL(/due=overdue/)
  await expect.poll(() => calls.work.at(-1)).toContain('due=overdue')
  await expect(page.getByTestId('work-blocked')).not.toContainText('Ship release notes')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: 'Save filter' }).click()
  const form = page.getByRole('dialog', { name: 'Save filter' })
  await form.getByLabel('Name').fill('Late work')
  await form.getByLabel('Pin to the sidebar').check()
  await form.getByRole('button', { name: 'Save' }).click()
  await expect(form).toBeHidden()
  expect(calls.saved).toEqual({
    name: 'Late work',
    boardId: null,
    query: 'due=overdue',
    pinned: true,
  })

  const saved = page.getByTestId('sidebar-saved')
  await expect(saved.getByRole('link', { name: 'Late work' })).toBeVisible()

  await page.getByRole('link', { name: 'Home' }).click()
  await expect(page).toHaveURL(/\/$/)
  await saved.getByRole('link', { name: 'Late work' }).click()
  await expect(page).toHaveURL(/\/my-work\?due=overdue$/)
  await expect(page.getByRole('button', { name: 'Filter, 1 active' })).toBeVisible()
  await page.getByRole('link', { name: /Fix the login page/ }).waitFor()
})

test('my work and saved filters are in the command palette', async ({ page }) => {
  await mockApi(page)
  await page.goto('/')
  await expect(page.getByRole('button', { name: 'Search' })).toBeVisible()

  await page.keyboard.press('ControlOrMeta+k')
  const palette = page.getByRole('dialog', { name: 'Search boards, cards and comments' })
  await expect(palette).toBeVisible()
  await palette.getByRole('option', { name: /My work/ }).click()
  await expect(page).toHaveURL(/\/my-work$/)
})
