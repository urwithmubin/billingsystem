# Design system

Every page of the web app uses this system. Read it before you add or change a page. Tokens live in the `@theme` block of
`web/src/index.css`; components live in `web/src/components`.

- Genre: modern-minimal, app scope. A dense, calm business tool: white surfaces on a pale canvas, hairline rules, one blue.
- Signature: the settlement strip (`SettlementStrip`), one bar that shows how money or a document is split.

## Tokens

| Purpose | Token |
| --- | --- |
| Page, card, table head, chip background | `canvas`, `surface`, `sunken`, `well` |
| Lines | `rule`, `rule-strong` (controls) |
| Text | `ink`, `ink-2`, `muted`; `faint` is for icons only, never for text |
| Action, link, selection | `accent-600`, `accent-700`, `accent-50` |
| State | `good`, `warn`, `bad`, each with `-tint` and `-rule` |
| Bars and meters | `fill-calm`, `fill-warn`, `fill-high`, `fill-bad`, `fill-good` |
| Charts | `series-1`, `series-2` |
| Shape and depth | `rounded-control`, `rounded-card`, `shadow-card`, `shadow-pop` |

Use the tokens, never a hex value or a stock Tailwind colour such as `slate-500`. The face is Inter; figures use `tabular-nums`.

## Page patterns

- **Every page** starts with `PageHeader` (title, status, one line of help, actions). A page or dialog has one primary button.
- **List**: `ListCard` with `StatusTabs`, `SearchInput` and filters on one line, then `DataTable` and `Pager`. Rows open the record.
- **Document list with options** (quotes, sales orders, delivery challans, e-way bills): `RecordList`. It adds picking rows, sorting, column
  choice and widths, export, and the "List options" menu to the list pattern. A page passes its columns, its own menu items and its bulk actions.
- **Master, user or role form**: `Modal sheet`, with the buttons in `DialogFooter`.
- **Document** (quote, order, challan, invoice, expense, credit note): `PageHeader sticky back`, details beside totals, then the lines at full width, then
  notes, history and attachments. Less-used and destructive actions go in `ActionMenu`.
  Sales documents share `PartyCard`, `LinesCard`, `TotalsCard`, `NotesCard` and `LinkedCard` from `pages/sales/SalesForm.tsx`.
- **Report**: `ReportHeader`, a `.filter-bar`, the table in a `Card`, then `Totals`.
- **Print**: a document prints from its own `/print` page, built from the parts in `web/src/print/PrintSheet.tsx`: letterhead, title band, `Meta`,
  two `PartyBlock`s, `Items`, `Totals` beside the words, then `Signatures`. A report prints through `ReportHeader`, which adds the letterhead,
  title and period; `print.css` restyles its table. Every page is A4 with the border and page number. Do not print a blank label.
- **Figures**: `Stat` inside a `.stat-strip`, not a row of separate boxes.
- **Switching views**: `Tabs` or `LinkTabs`, never a row of primary and secondary buttons.
- **Messages**: `Notice` (info, good, warn, bad). `PageState` while a record loads or when it cannot.

## Rules

- Labels are sentence case. No tracked capitals, no eyebrows, no emoji or text symbols as icons (use `Icon`), no arrows in link text.
- Every input has a visible label or an `aria-label`; every icon button uses `IconButton` with a label.
- The `danger` button is only for the button that confirms a cancel or delete.
- State is never shown by colour alone: a badge, a label or a sign says it too.
- Animate `transform` and `opacity` only. Reduced motion is handled in `index.css`.
- The page itself never scrolls sideways at 390px wide. Wide tables scroll inside `relative overflow-x-auto`.
- Do not put a card inside a card, use gradients, or show a figure the API does not return.
