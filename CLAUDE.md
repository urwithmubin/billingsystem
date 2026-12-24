# Working on this repository

## Pages and other UI

Any development that adds or changes a page or other UI must match the design of the existing pages:

1. Use the `ui-ux-pro-max` skill for the work, and the `hallmark` skill (app scope) where possible.
2. Follow `design.md`. It is the locked design system: reuse its tokens, components and page patterns instead of adding new ones.
3. Check the page at 1440px and 390px wide, with the keyboard, and in its loading, empty and error states.
4. Run `npx tsc -b`, `npm run lint` and `npm run build` in `web`.
