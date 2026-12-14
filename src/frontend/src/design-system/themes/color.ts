/** Colour utilities used to apply tenant branding safely (spec §22: branding must not break accessibility). */

export interface Rgb { r: number; g: number; b: number }

export function parseHex(hex: string): Rgb | null {
  const m = /^#?([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(hex.trim());
  if (!m) return null;
  let h = m[1];
  if (h.length === 3) h = h.split('').map((c) => c + c).join('');
  const n = parseInt(h, 16);
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255 };
}

export function toHex({ r, g, b }: Rgb): string {
  const c = (v: number) => Math.round(Math.min(255, Math.max(0, v))).toString(16).padStart(2, '0');
  return `#${c(r)}${c(g)}${c(b)}`;
}

function channel(v: number): number {
  const s = v / 255;
  return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
}

export function luminance(rgb: Rgb): number {
  return 0.2126 * channel(rgb.r) + 0.7152 * channel(rgb.g) + 0.0722 * channel(rgb.b);
}

export function contrastRatio(a: Rgb, b: Rgb): number {
  const la = luminance(a);
  const lb = luminance(b);
  const [hi, lo] = la > lb ? [la, lb] : [lb, la];
  return (hi + 0.05) / (lo + 0.05);
}

export function mix(a: Rgb, b: Rgb, weight: number): Rgb {
  return { r: a.r * (1 - weight) + b.r * weight, g: a.g * (1 - weight) + b.g * weight, b: a.b * (1 - weight) + b.b * weight };
}

const WHITE: Rgb = { r: 255, g: 255, b: 255 };
const BLACK: Rgb = { r: 0, g: 0, b: 0 };

/** Darkens the colour until white text on it meets the target contrast (default WCAG AA 4.5:1). */
export function ensureContrastOnWhite(hex: string, target = 4.5): string | null {
  const rgb = parseHex(hex);
  if (!rgb) return null;
  let current = rgb;
  for (let i = 0; i < 20 && contrastRatio(current, WHITE) < target; i++) {
    current = mix(current, BLACK, 0.08);
  }
  return toHex(current);
}

export function shade(hex: string, amount: number): string {
  const rgb = parseHex(hex);
  return rgb ? toHex(mix(rgb, BLACK, amount)) : hex;
}

export function tint(hex: string, amount: number): string {
  const rgb = parseHex(hex);
  return rgb ? toHex(mix(rgb, WHITE, amount)) : hex;
}
