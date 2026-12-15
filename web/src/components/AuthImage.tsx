import React from 'react'
import { Image } from 'antd'
import { api } from '../api/client'

/** Authenticated image (photos need the bearer token). */
export function AuthImage({ src, ...rest }: { src: string } & React.ComponentProps<typeof Image>) {
  const [url, setUrl] = React.useState<string>()
  React.useEffect(() => {
    let u: string | undefined
    api
      .get(src, { responseType: 'blob' })
      .then((r) => {
        u = URL.createObjectURL(r.data)
        setUrl(u)
      })
      .catch(() => undefined)
    return () => {
      if (u) URL.revokeObjectURL(u)
    }
  }, [src])
  return url ? <Image src={url} {...rest} /> : <div style={{ width: rest.width ?? 160, height: 120, background: 'rgba(128,128,128,.15)', borderRadius: 6 }} />
}

export function PhotoPreview({ id, width = 160, height = 120 }: { id: string; width?: number; height?: number }) {
  const [full, setFull] = React.useState<string>()
  return (
    <AuthImage
      src={`/houses/photos/${id}?thumb=true`}
      width={width}
      height={height}
      style={{ objectFit: 'cover', borderRadius: 6 }}
      preview={{
        src: full,
        onVisibleChange: (v) => {
          if (v && !full) api.get(`/houses/photos/${id}`, { responseType: 'blob' }).then((r) => setFull(URL.createObjectURL(r.data)))
        },
      }}
    />
  )
}
