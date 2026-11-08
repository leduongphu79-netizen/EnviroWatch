// Mau muc do do server cap; chu tren nen do phai doc duoc (frontend-design §3.6).

const FALLBACK = '#9e9e9e';
const WHITE = '#ffffff';
const BLACK = '#000000';

/** Gia tri gan vao CSS phai dung dang #rrggbb, du la tu server. */
export function safeColor(value: string | null | undefined): string {
  return typeof value === 'string' && /^#[0-9a-f]{6}$/i.test(value) ? value : FALLBACK;
}

function relativeLuminance(hex: string): number {
  const channel = (start: number): number => {
    const v = parseInt(hex.slice(start, start + 2), 16) / 255;
    return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
  };

  return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
}

export function contrastRatio(a: string, b: string): number {
  const [hi, lo] = [relativeLuminance(a), relativeLuminance(b)].sort((x, y) => y - x) as [number, number];
  return (hi + 0.05) / (lo + 0.05);
}

/** Chon chu den hoac trang theo tuong phan lon hon. */
export function readableTextColor(background: string): string {
  const color = safeColor(background);
  return contrastRatio(color, WHITE) >= contrastRatio(color, BLACK) ? WHITE : BLACK;
}
