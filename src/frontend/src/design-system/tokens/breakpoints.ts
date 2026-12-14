/** Breakpoint tokens (px). Mirrors the documented values in tokens.css. */
export const breakpoints = { sm: 480, md: 768, lg: 1024, xl: 1280 } as const;
export type Breakpoint = keyof typeof breakpoints;
export const mediaUp = (bp: Breakpoint) => `(min-width: ${breakpoints[bp]}px)`;
