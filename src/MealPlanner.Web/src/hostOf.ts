/** "example.com" for a web address, or '' when it isn't one. */
export function hostOf(url: string) {
  try { return new URL(url).hostname.replace(/^www\./, '') } catch { return '' }
}
