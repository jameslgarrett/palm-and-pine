import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import './index.css'
import App from './App.tsx'
import Visits from './Visits.tsx'
import Home from './pages/Home.tsx'
import Recipes from './pages/Recipes.tsx'
import RecipeForm from './pages/RecipeForm.tsx'
import CookMode from './pages/CookMode.tsx'
import Review from './pages/Review.tsx'
import ReviewGroceries from './pages/ReviewGroceries.tsx'
import ReadyToOrder from './pages/ReadyToOrder.tsx'
import PlanPicker from './pages/PlanPicker.tsx'
import OwnPlan from './pages/OwnPlan.tsx'
import Settings from './pages/Settings.tsx'
import Admin from './pages/Admin.tsx'
import HouseholdAdmin from './pages/HouseholdAdmin.tsx'
import PersonAdmin from './pages/PersonAdmin.tsx'
import AuditLog from './pages/AuditLog.tsx'
import UserProfile from './pages/UserProfile.tsx'
import Join from './pages/Join.tsx'
import NewPassword from './pages/NewPassword.tsx'
import Guests from './pages/Guests.tsx'
import GuestInvitation from './pages/GuestInvitation.tsx'
import Bar from './pages/Bar.tsx'
import Stores from './pages/Stores.tsx'
import RegularItems from './pages/RegularItems.tsx'
import Spending from './pages/Spending.tsx'
import PrintPlan from './pages/print/PrintPlan.tsx'
import PrintGrocery from './pages/print/PrintGrocery.tsx'
import PrintRecipe from './pages/print/PrintRecipe.tsx'
import { AuthProvider } from './auth.tsx'

const router = createBrowserRouter([
  {
    element: <Visits />,
    children: [
      {
        id: 'app',
        path: '/',
        element: <App />,
        children: [
          { index: true, element: <Home /> },
          { path: 'recipes', element: <Recipes /> },
          { path: 'recipes/new', element: <RecipeForm /> },
          { path: 'recipes/edit/:id', element: <RecipeForm /> },
          { path: 'cook/:id', element: <CookMode /> },
          { path: 'review', element: <Review /> },
          { path: 'groceries', element: <ReviewGroceries /> },
          { path: 'order', element: <ReadyToOrder /> },
          { path: 'pick', element: <PlanPicker /> },
          { path: 'own-plan', element: <OwnPlan /> },
          { path: 'settings', element: <Settings /> },
          { path: 'guests', element: <Guests /> },
          { path: 'bar', element: <Bar /> },
          { path: 'stores', element: <Stores /> },
          { path: 'regular-items', element: <RegularItems /> },
          { path: 'spending', element: <Spending /> },
          { path: 'admin', element: <Admin /> },
          { path: 'admin/households/:id', element: <HouseholdAdmin /> },
          { path: 'admin/people/:id', element: <PersonAdmin /> },
          { path: 'admin/log', element: <AuditLog /> },
          { path: 'me', element: <UserProfile /> },
        ],
      },
      // An invitation link, for someone who may have no account yet. Its secret comes after the #.
      { path: '/join', element: <Join /> },
      // For somebody who forgot their password. Its secret comes after the # too.
      { path: '/new-password', element: <NewPassword /> },
      // A dinner guest's own link. It needs no account at all.
      { path: '/guest', element: <GuestInvitation /> },
      // Standalone print views (no app chrome) — opened in a new window, auto-print on load.
      { path: '/print/plan/:id', element: <PrintPlan /> },
      { path: '/print/grocery/:id', element: <PrintGrocery /> },
      { path: '/print/recipe/:id', element: <PrintRecipe /> },
    ],
  },
])

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AuthProvider>
      <RouterProvider router={router} />
    </AuthProvider>
  </StrictMode>,
)
