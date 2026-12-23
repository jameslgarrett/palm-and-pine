import { useState } from 'react'
import { copyText } from './clipboard'

/** `openLabel` is null for a link that is only meant for someone else. */
export function LinkActions({ url, title, openLabel = 'Open Page' }: { url: string; title: string; openLabel?: string | null }) {
  const [msg, setMsg] = useState('')

  async function copy() {
    try { await copyText(url); setMsg('Link copied') }
    catch { setMsg('Could not copy. Touch and hold the address to copy it.') }
    setTimeout(() => setMsg(''), 4000)
  }

  return (
    <div className="space-y-3">
      <p className="text-footnote text-secondary break-all select-all">{url}</p>
      <div className="flex flex-wrap gap-2 text-subhead">
        {openLabel && <a href={url} target="_blank" rel="noreferrer" className="btn bg-tint-fill text-white">{openLabel}</a>}
        {'share' in navigator && ( // only on https (or localhost)
          <button type="button" onClick={() => navigator.share({ title, url }).catch(() => {})}
            className="btn bg-fill">Share</button>
        )}
        <button type="button" onClick={copy} className="btn bg-fill">Copy Link</button>
        <span role="status" className="self-center text-green">{msg}</span>
      </div>
    </div>
  )
}
