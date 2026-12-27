// Line icons drawn for this app. (Apple's SF Symbols may not be used on websites.)
const PATHS = {
  alert: 'M12 4 3.2 19.2a1 1 0 0 0 .9 1.5h15.8a1 1 0 0 0 .9-1.5zM12 10v4.5M12 17.4v.2',
  arrowUp: 'M12 19V5M6 11l6-6 6 6',
  bag: 'M5.5 8h13l1 11.4a1.5 1.5 0 0 1-1.5 1.6H6a1.5 1.5 0 0 1-1.5-1.6zM8.5 10.5V7a3.5 3.5 0 0 1 7 0v3.5',
  book: 'M12 6.5C10 5 7 4.6 3.5 5v13.5c3.5-.4 6.5 0 8.5 1.5 2-1.5 5-1.9 8.5-1.5V5C17 4.6 14 5 12 6.5zM12 6.5V20',
  calendar: 'M7 5h10a3.5 3.5 0 0 1 3.5 3.5V17a3.5 3.5 0 0 1-3.5 3.5H7A3.5 3.5 0 0 1 3.5 17V8.5A3.5 3.5 0 0 1 7 5zM3.5 10h17M8 3v3.5M16 3v3.5',
  camera: 'M4 8.5h3.5L9 6h6l1.5 2.5H20a1 1 0 0 1 1 1V18a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18V9.5a1 1 0 0 1 1-1zM12 10a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7z',
  cart: 'M3 4h2.2l2.3 11h10.2l2-7.8H6M9 19.5h.01M16.5 19.5h.01',
  check: 'M5 12.5l4.5 4.5L19 7',
  clock: 'M12 3.5a8.5 8.5 0 1 0 0 17 8.5 8.5 0 0 0 0-17zM12 7.5V12l3 2',
  copy: 'M11 8.5h7a2.5 2.5 0 0 1 2.5 2.5v7a2.5 2.5 0 0 1-2.5 2.5h-7A2.5 2.5 0 0 1 8.5 18v-7A2.5 2.5 0 0 1 11 8.5zM15.5 8.5V6A2.5 2.5 0 0 0 13 3.5H6A2.5 2.5 0 0 0 3.5 6v7A2.5 2.5 0 0 0 6 15.5h2.5',
  down: 'M6 9.5l6 6 6-6',
  edit: 'M4 20l1-4.5L16 4.5a2.1 2.1 0 0 1 3 0l.5.5a2.1 2.1 0 0 1 0 3L8.5 19zM14 6.5l3.5 3.5',
  flame: 'M12 3c.5 3.5 5.5 5.5 5.5 11a5.5 5.5 0 0 1-11 0c0-2.5 1.3-4 2.3-5 .2 1.6.9 2.5 1.7 2.8C10.2 9 10.5 5.5 12 3z',
  fork: 'M7 3v18M4.5 3v4a2.5 2.5 0 0 0 5 0V3M17 21V3c-1.5.5-2.5 2-2.5 4.5V14H17',
  glass: 'M7 3.5h10c.3 5.4-1.7 9-5 9s-5.3-3.6-5-9zM12 12.5v8M8.5 20.5h7M7.2 7.5h9.6',
  heart: 'M12 20s-7.5-4.6-7.5-10A4.3 4.3 0 0 1 12 7.2 4.3 4.3 0 0 1 19.5 10c0 5.4-7.5 10-7.5 10z',
  house: 'M4 11l8-7 8 7M6 9.5V20h12V9.5M10 20v-5.5h4V20',
  left: 'M14.5 5.5L8 12l6.5 6.5',
  list: 'M9.5 6.5h11M9.5 12h11M9.5 17.5h11M4.5 6.5h.01M4.5 12h.01M4.5 17.5h.01',
  open: 'M7 17L17 7M9 7h8v8',
  people: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM2.5 20c0-3.6 2.9-6 6.5-6s6.5 2.4 6.5 6M16 4.3a3.5 3.5 0 0 1 0 6.4M18 14.3c2.1.8 3.5 2.8 3.5 5.7',
  pdf: 'M14 3H7.5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h9a2 2 0 0 0 2-2V7.5zM14 3v4.5h4.5M12 11v6M9.5 14.5L12 17l2.5-2.5',
  plus: 'M12 5v14M5 12h14',
  printer: 'M7 9V4h10v5M7 17H5.5a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2h13a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H17M7 14h10v6H7z',
  refresh: 'M19.5 12a7.5 7.5 0 1 1-2.2-5.3L19.5 9M19.5 4.5V9H15',
  right: 'M9.5 5.5L16 12l-6.5 6.5',
  search: 'M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM15.5 15.5l5 5',
  sparkle: 'M12 3.5l2 6.5 6.5 2-6.5 2-2 6.5-2-6.5-6.5-2 6.5-2z',
  suitcase: 'M6.5 8h11A2.5 2.5 0 0 1 20 10.5V17a2.5 2.5 0 0 1-2.5 2.5h-11A2.5 2.5 0 0 1 4 17v-6.5A2.5 2.5 0 0 1 6.5 8zM9 8V5.5h6V8',
  timer: 'M12 6a7.5 7.5 0 1 0 0 15 7.5 7.5 0 0 0 0-15zM12 13.5v-4M9.5 3h5',
  upDown: 'M8.5 9.5L12 6l3.5 3.5M8.5 14.5L12 18l3.5-3.5',
  x: 'M6.5 6.5l11 11M17.5 6.5l-11 11',
} as const

export type IconName = keyof typeof PATHS

export function Icon({ name, className = 'size-5', filled = false }: { name: IconName; className?: string; filled?: boolean }) {
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true" className={`shrink-0 ${className}`} fill={filled ? 'currentColor' : 'none'}
      stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
      <path d={PATHS[name]} />
    </svg>
  )
}
