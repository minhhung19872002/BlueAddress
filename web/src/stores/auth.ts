import { create } from 'zustand'
import { persist } from 'zustand/middleware'

export interface Me {
  id: string
  username: string
  fullName: string
  email?: string
  phone?: string
  avatarUrl?: string
  accountLevel: 'System' | 'Commune' | 'Hamlet'
  accountLevelLabel: string
  department?: string
  adminUnit?: string
  roles: string[]
  permissions: string[]
  mustChangePassword: boolean
  scope: { level: string; communeId?: string; hamletId?: string; description: string }
}

interface AuthState {
  token: string | null
  me: Me | null
  mustChangePassword: boolean
  setToken: (t: string, mustChange?: boolean) => void
  setMe: (m: Me) => void
  clear: () => void
  can: (...perms: string[]) => boolean
}

export const useAuth = create<AuthState>((set, get) => ({
  token: null,
  me: null,
  mustChangePassword: false,
  setToken: (token, mustChange) => set({ token, mustChangePassword: !!mustChange }),
  setMe: (me) => set({ me, mustChangePassword: me.mustChangePassword }),
  clear: () => set({ token: null, me: null }),
  can: (...perms) => {
    const p = get().me?.permissions ?? []
    return perms.some((x) => p.includes(x))
  },
}))

interface UiState {
  dark: boolean
  collapsed: boolean
  toggleDark: () => void
  setCollapsed: (c: boolean) => void
}

export const useUi = create<UiState>()(
  persist(
    (set) => ({
      dark: false,
      collapsed: false,
      toggleDark: () => set((s) => ({ dark: !s.dark })),
      setCollapsed: (collapsed) => set({ collapsed }),
    }),
    { name: 'ba-ui' },
  ),
)
