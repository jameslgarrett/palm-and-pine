// Readable names for the server's ItemCategory values. The PDF has the same ones (ItemCategories.Label).
const LABELS: Record<string, string> = {
  MeatDeli: 'Meat & Deli',
  BreadBakery: 'Bread & Bakery',
  PantryDry: 'Pantry',
  SpicesSeasonings: 'Spices & Seasonings',
  ToiletriesHousehold: 'Household',
}
/** Every category there is, in the order they are offered. */
export const ZONES = ['Produce', 'MeatDeli', 'Refrigerated', 'Frozen', 'BreadBakery', 'PantryDry', 'SpicesSeasonings', 'Snacks', 'Beverages', 'ToiletriesHousehold', 'Other']
export const zoneLabel = (category: string) => LABELS[category] ?? category
