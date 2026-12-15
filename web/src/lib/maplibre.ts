import * as maplibregl from 'maplibre-gl'
// MapLibre v6 ships its worker as a separate ES module; Vite's dependency pre-bundling breaks the default
// relative URL, so point it at the asset explicitly (works in dev and production builds).
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url'

maplibregl.setWorkerUrl(workerUrl)

export { maplibregl }
