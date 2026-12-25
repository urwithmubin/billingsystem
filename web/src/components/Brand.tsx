export const APP_NAME = 'Profit'
export const TAGLINE = 'Every Project. Every Rupee. Controlled.'

/** The square mark beside the product name. `public/favicon.svg` draws the same one for the browser tab. */
export const Mark = () => (
  <span aria-hidden="true" className="grid size-9 shrink-0 place-items-center rounded-card bg-accent-500 text-base font-bold text-white">{APP_NAME[0]}</span>
)
