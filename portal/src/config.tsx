import React from 'react'
import { api, type PublicConfig } from './api'

const Ctx = React.createContext<PublicConfig | null>(null)

export function ConfigProvider({ children }: { children: React.ReactNode }) {
  const [cfg, setCfg] = React.useState<PublicConfig | null>(null)
  React.useEffect(() => {
    api.get<PublicConfig>('/config/public').then((r) => setCfg(r.data)).catch(() => setCfg(null))
  }, [])
  return <Ctx.Provider value={cfg}>{children}</Ctx.Provider>
}

export const useConfig = () => React.useContext(Ctx)

/** Adds <meta name="robots" content="noindex"> while a page is mounted (CK-01 pages must not be indexed). */
export function useNoIndex() {
  React.useEffect(() => {
    const m = document.createElement('meta')
    m.name = 'robots'
    m.content = 'noindex, nofollow'
    document.head.appendChild(m)
    return () => m.remove()
  }, [])
}

export function useTitle(t: string) {
  React.useEffect(() => { document.title = `${t} – Tra cứu số nhà` }, [t])
}
