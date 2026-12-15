import axios from 'axios'

/** QT-10: send JS errors and map load times to /api/v1/telemetry (best-effort, batched). */
const queue: { kind: string; message?: string; valueMs?: number; url: string }[] = []
let timer: ReturnType<typeof setTimeout> | null = null

function flush() {
  timer = null
  if (!queue.length) return
  const batch = queue.splice(0, queue.length)
  axios.post('/api/v1/telemetry', batch, { headers: { 'X-BA-Client': 'web' } }).catch(() => undefined)
}

export function track(kind: string, message?: string, valueMs?: number) {
  queue.push({ kind, message: message?.slice(0, 1000), valueMs, url: location.pathname })
  if (!timer) timer = setTimeout(flush, 3000)
}

export function installTelemetry() {
  window.addEventListener('error', (e) => track('error', `${e.message} @ ${e.filename}:${e.lineno}`))
  window.addEventListener('unhandledrejection', (e) => track('error', `Unhandled: ${String(e.reason?.message ?? e.reason)}`))
}
