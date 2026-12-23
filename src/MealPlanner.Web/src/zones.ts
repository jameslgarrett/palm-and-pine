// Readable names for the server's ItemCategory values.
const LABELS: Record<string, string> = {
  MeatDeli: 'Meat & Deli',
  BreadBakery: 'Bread & Bakery',
  PantryDry: 'Pantry',
  SpicesSeasonings: 'Spices & Seasonings',
  ToiletriesHousehold: 'Household',
}
/** Every category a recipe's ingredient can have, in the order they are offered. */
export const ZONES = ['Produce', 'MeatDeli', 'Refrigerated', 'Frozen', 'BreadBakery', 'PantryDry', 'SpicesSeasonings', 'Snacks', 'Beverages', 'ToiletriesHousehold', 'Other']
export const zoneLabel = (category: string) => LABELS[category] ?? category
