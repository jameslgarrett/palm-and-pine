const COLORS = ['bg-chart-1', 'bg-chart-2', 'bg-chart-3', 'bg-chart-4']

/** Each store keeps its color, whichever months are shown. From the fifth one on they share a gray: more colors would look alike. */
export const storeColor = (stores: string[], store: string) => COLORS[stores.indexOf(store)] ?? 'bg-secondary'
