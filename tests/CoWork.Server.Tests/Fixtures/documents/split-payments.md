# Split payments

Let a buyer pay for one order with **two cards**, choosing how much goes on *each*. It replaces the `use another card` retry, see [the retry notes](https://docs.lumen.test/retry "Retry notes") for why.

## Who pays what

On the payment step, "Split between two cards" opens a second card form.
Both cards are checked before we show the split as possible.

1. The buyer picks the first card.
2. They type the amount for it; the rest goes on the second.
3. **Pay** charges both, or neither.

Rounding:

- Shares are in the order's currency, to its smallest unit.
- A third of 10.00 is 3.33, so *one cent* has to go somewhere:
  - the **first** card takes it.

> Refunds go back to the cards in the same proportions,
> newest card first.

```ts
export function split(total: number, first: number) {
  return [first, total - first]
}
```

---

Edge cases, from researcher\
and Sam: ![a card that expires](https://files.lumen.test/expired.png "Expired card")

7) One card expires between the check and the charge.

8) The second card is the same as the first.
