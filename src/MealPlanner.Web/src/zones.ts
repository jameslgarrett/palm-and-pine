// Readable names for the server's ItemCategory values. The PDF has the same ones (ItemCategories.Label).
const LABELS: Record<string, string> = {
  MeatDeli: 'Meat & Deli',
  BreadBakery: 'Bread & Bakery',
  PantryDry: 'Pantry',
  SpicesSeasonings: 'Spices & Seasonings',
  ToiletriesHousehold: 'Household',
}
/** Every category there is, in the order most people walk past them (ItemCategories.WalkingOrder on the server). */
export const ZONES = ['Produce', 'BreadBakery', 'MeatDeli', 'PantryDry', 'SpicesSeasonings', 'Snacks', 'Beverages', 'ToiletriesHousehold', 'Other', 'Refrigerated', 'Frozen']
export const zoneLabel = (category: string) => LABELS[category] ?? category
