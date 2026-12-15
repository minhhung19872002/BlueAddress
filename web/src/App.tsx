import React from 'react'
import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { Result, Spin, Button } from 'antd'
import { api } from './api/client'
import { refreshToken } from './api/client'
import { useAuth } from './stores/auth'
import AppLayout from './layouts/AppLayout'
import LoginPage from './pages/LoginPage'
import { routes } from './routes'

function RequireAuth({ children }: { children: React.ReactNode }) {
  const { token, me, setMe } = useAuth()
  const loc = useLocation()
  const [booting, setBooting] = React.useState(!token)

  React.useEffect(() => {
    let alive = true
    ;(async () => {
      if (!useAuth.getState().token) await refreshToken()
      if (useAuth.getState().token && !useAuth.getState().me) {
        try {
          const r = await api.get('/me')
          if (alive) setMe(r.data)
        } catch {
          /* handled by interceptor */
        }
      }
      if (alive) setBooting(false)
    })()
    return () => {
      alive = false
    }
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  if (booting) return <Spin fullscreen tip="Đang tải..." />
  if (!token) return <Navigate to="/login" replace state={{ from: loc.pathname + loc.search }} />
  if (!me) return <Spin fullscreen />
  return <>{children}</>
}

export function Guard({ perms, children }: { perms?: string[]; children: React.ReactNode }) {
  const can = useAuth((s) => s.can)
  if (perms && perms.length && !can(...perms))
    return <Result status="403" title="Không có quyền truy cập" subTitle="Tài khoản của bạn không được cấp quyền cho chức năng này." />
  return <>{children}</>
}

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route
        element={
          <RequireAuth>
            <AppLayout />
          </RequireAuth>
        }
      >
        {routes.map((r) => (
          <Route
            key={r.path}
            path={r.path}
            element={
              <Guard perms={r.perms}>
                <React.Suspense fallback={<Spin style={{ margin: 40 }} />}>
                  <r.component />
                </React.Suspense>
              </Guard>
            }
          />
        ))}
        <Route path="*" element={<Result status="404" title="Không tìm thấy trang" extra={<Button href="/">Về trang chủ</Button>} />} />
      </Route>
    </Routes>
  )
}
