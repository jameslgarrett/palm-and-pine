// A list of words in one text field, with commas between them.
export const csv = (a: string[]) => a.join(', ')
export const parseCsv = (s: string) => s.split(',').map((x) => x.trim()).filter(Boolean)
