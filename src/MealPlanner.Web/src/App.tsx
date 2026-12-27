import { useEffect } from 'react'
import { NavLink, Outlet } from 'react-router'
import { useAuth } from './useAuth'
import Login from './pages/Login'
import NoHousehold from './pages/NoHousehold'
import { GenerationProvider } from './GenerationContext'
import { Icon, type IconName } from './Icon'
import { prepareForStore } from './liveGroceries'
import { keepApp } from './offline'

const tabs: { to: string; label: string; icon: IconName; end: boolean }[] = [
  { to: '/', label: 'This Week', icon: 'calendar', end: true },
  { to: '/recipes', label: 'Recipes', icon: 'book', end: false },
  { to: '/review', label: 'Meals', icon: 'fork', end: false },
  { to: '/groceries', label: 'Groceries', icon: 'cart', end: false },
  { to: '/order', label: 'Order', icon: 'bag', end: false },
  { to: '/settings', label: 'Household', icon: 'house', end: false },
]

export default function App() {
  const auth = useAuth()
  const ready = !!auth.email && auth.tenants.length > 0   // the account has loaded, so there is a connection
  useEffect(() => {
    if (!ready) return
    keepApp().catch(() => {})   // it is there for a bad connection, so without it nothing else changes
    prepareForStore().catch(() => {})
  }, [ready])

  if (!auth.authed) return <Login />
  if (auth.email && auth.tenants.length === 0) return <NoHousehold />   // the email is there once the account has loaded

  return (
    <GenerationProvider>
      <main className="mx-auto min-h-svh w-full max-w-3xl px-4 pt-[env(safe-area-inset-top)] pb-32 wide:pb-12 short:min-h-0 short:pb-4 print:p-0">
        <Outlet />
      </main>

      <nav aria-label="Main" className="tabbar glass print:hidden">
        {tabs.map((t) => (
          <NavLink key={t.to} to={t.to} end={t.end}>
            <Icon name={t.icon} className="size-6" />
            {t.label}
          </NavLink>
        ))}
      </nav>
    </GenerationProvider>
  )
}
