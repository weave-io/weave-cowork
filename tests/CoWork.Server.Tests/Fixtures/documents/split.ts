// Lumen Labs checkout: splitting one order's total between two cards
export interface Share { card: string; amount: number }

export function split(total: number, first: number): Share[] {
  if (first > total) throw new Error('The first card takes more than the total')
  return [{ card: 'first', amount: first }, { card: 'second', amount: total - first }]
}
