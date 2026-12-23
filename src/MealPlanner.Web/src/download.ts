// Trigger a browser download for a Blob. The anchor MUST be attached to the DOM
// before clicking — Chrome ignores the `download` filename on a detached anchor
// and saves the blob under its URL's UUID with no extension.
export function saveBlob(filename: string, blob: Blob) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  a.style.display = 'none'
  document.body.appendChild(a)
  a.click()
  setTimeout(() => { a.remove(); URL.revokeObjectURL(url) }, 1000)
}
