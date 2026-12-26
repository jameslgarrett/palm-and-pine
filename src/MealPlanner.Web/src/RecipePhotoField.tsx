import { useRef, useState } from 'react'
import { FoodImage } from './foodImage'
import { Icon } from './Icon'
import { smallPhoto } from './photoFile'
import { Spinner } from './Spinner'

/** The recipe's picture in its form, to tap or drop an own photo on. `photo` is the own one, `webPicture` the page's. */
export function RecipePhotoField({ name, photo, webPicture, onChange, reading, onReading }: {
  name: string; photo: string | null; webPicture: string | null; onChange: (jpeg: Blob | null) => void
  reading: boolean; onReading: (reading: boolean) => void   // the recipe can't be saved meanwhile
}) {
  const fileRef = useRef<HTMLInputElement>(null)
  const [dragging, setDragging] = useState(false)
  const [problem, setProblem] = useState('')

  async function use(file?: File) {
    if (!file || reading) return
    onReading(true); setProblem('')
    try { onChange(await smallPhoto(file)) } catch { setProblem('This file could not be read as a photo. Try another one.') } finally { onReading(false) }
  }

  return (
    <section aria-label="Photo" className={`space-y-3 rounded-3xl ${dragging ? 'bg-fill' : ''}`}
      onDragOver={(e) => { e.preventDefault(); setDragging(true) }} onDragLeave={() => setDragging(false)}
      onDrop={(e) => { e.preventDefault(); setDragging(false); use(e.dataTransfer.files[0]) }}>
      {(photo || webPicture) && <FoodImage recipe={{ name, photoUrl: photo, imageUrl: webPicture }} className="h-44 rounded-3xl" emojiClass="text-7xl" />}
      <div className="flex flex-wrap justify-center gap-2">
        <button type="button" onClick={() => fileRef.current?.click()} disabled={reading} className="btn bg-fill px-4 text-subhead text-tint">
          {reading ? <Spinner /> : <Icon name="camera" />}{photo ? 'Change Photo' : webPicture ? 'Use Your Own Photo' : 'Add a Photo'}
        </button>
        {photo && <button type="button" onClick={() => onChange(null)} disabled={reading} className="btn bg-fill px-4 text-subhead text-red">Remove Photo</button>}
      </div>
      {problem && <p role="alert" className="text-center text-subhead text-red">{problem}</p>}
      <input ref={fileRef} type="file" accept="image/*" aria-label="Photo file" className="hidden"
        onChange={(e) => { use(e.target.files?.[0]); e.target.value = '' }} />   {/* so the same file can be chosen again */}
    </section>
  )
}
