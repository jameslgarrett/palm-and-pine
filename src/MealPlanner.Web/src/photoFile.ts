/**
 * Makes a photo small enough to keep: by default sharp on a full screen, and about 0.3 MB. Drawing it again also turns it upright and leaves out what a phone saves with a
 * photo, such as the place it was taken. Throws when the browser can't read the file.
 */
export async function smallPhoto(file: Blob, longestSide = 1600): Promise<Blob> {
  const address = URL.createObjectURL(file)
  try {
    const photo = new Image()
    photo.src = address
    await photo.decode()
    const scale = Math.min(1, longestSide / Math.max(photo.naturalWidth, photo.naturalHeight))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(photo.naturalWidth * scale)
    canvas.height = Math.round(photo.naturalHeight * scale)
    const paint = canvas.getContext('2d')!
    paint.fillStyle = '#fff'   // a JPEG has no transparent parts; they would turn black
    paint.fillRect(0, 0, canvas.width, canvas.height)
    paint.drawImage(photo, 0, 0, canvas.width, canvas.height)
    const jpeg = await new Promise<Blob | null>((done) => canvas.toBlob(done, 'image/jpeg', 0.82))
    if (!jpeg) throw new Error('not a photo')
    return jpeg
  } finally {
    URL.revokeObjectURL(address)
  }
}
