import { useEffect, useState } from 'react'
import { api, type ClaudeKey } from './api'
import { claudeDesktopConfig, worksFromAnywhere } from './claudeDesktop'
import { copyText } from './clipboard'
import { Group } from './ui'
import { useAnswer } from './useAnswer'

// Household settings card: the signed-in person's own key for Claude Desktop. The key is only shown right after it is made.
export default function ClaudeDesktopSettings() {
  const [mine, show] = useAnswer<ClaudeKey | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [copied, setCopied] = useState('')

  useEffect(() => { show(api.claudeKey()).catch(() => setError('Could not load your Claude Desktop key.')) }, [show])

  async function run(action: () => Promise<ClaudeKey>) {
    setBusy(true); setError(''); setCopied('')
    try { await show(action()) } catch { setError('That didn’t work. Please try again.') } finally { setBusy(false) }
  }
  const make = () => run(api.createClaudeKey)
  const replace = () => {
    if (confirm('Replace your key? Claude Desktop stops working with the current one right away, until you give it the new one.')) make()
  }
  const turnOff = () => {
    if (confirm('Turn off your key? Claude Desktop can no longer open this household.'))
      run(async () => { await api.deleteClaudeKey(); return { madeAt: null, address: mine?.address ?? '' } })
  }
  async function copy(text: string) {
    try { await copyText(text); setCopied('Copied') }
    catch { setCopied('Could not copy. Select the text to copy it.') }
  }

  const config = mine?.key ? claudeDesktopConfig({ ...mine, key: mine.key }) : null

  return (
    <Group title="Claude Desktop">
      {error && <p role="alert" className="px-4 py-3 text-subhead text-red">{error}</p>}
      {mine && !mine.madeAt && (
        <div className="space-y-3 p-4">
          <p className="text-subhead text-secondary">
            Plan meals, save recipes and build the grocery list by talking to Claude on your computer. This makes a private key
            that can read and change this household’s recipes, plans and groceries, so keep it to yourself.
          </p>
          <button type="button" onClick={make} disabled={busy} className="btn bg-tint-fill text-white">Make My Key</button>
        </div>
      )}
      {config && (
        <div className="space-y-3 p-4">
          <h3 className="font-semibold">Add This to Claude Desktop</h3>
          <p className="text-subhead text-secondary">
            Copy it now, because your key is shown only once. In Claude Desktop, open Settings, Developer, Edit Config. Paste this
            into the file, save it, and restart Claude Desktop. If the file already lists other servers, add only
            the “mealplanner” part to them.{!worksFromAnywhere() && ' It only works on the computer that runs this app.'}
          </p>
          <pre tabIndex={0} aria-label="Settings for Claude Desktop" className="overflow-x-auto rounded-xl bg-fill p-3 text-footnote select-all">{config}</pre>
          <div className="flex flex-wrap gap-2 text-subhead">
            <button type="button" onClick={() => copy(config)} className="btn bg-tint-fill text-white">Copy Settings</button>
            <span role="status" className="self-center text-green">{copied}</span>
          </div>
        </div>
      )}
      {mine?.madeAt && (
        <>
          {!config && (
            <p className="p-4 text-subhead text-secondary">
              You made a key on {new Date(mine.madeAt).toLocaleDateString(undefined, { dateStyle: 'long' })}. Claude Desktop can
              open this household with it until you replace it or turn it off. Lost it? Replace it to get a new one.
            </p>
          )}
          <button type="button" onClick={replace} disabled={busy} className="block min-h-12 w-full px-4 text-left text-tint disabled:opacity-40">Replace Key</button>
          <button type="button" onClick={turnOff} disabled={busy} className="block min-h-12 w-full px-4 text-left text-red disabled:opacity-40">Turn Off Key</button>
        </>
      )}
    </Group>
  )
}
