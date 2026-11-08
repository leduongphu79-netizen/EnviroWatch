// Chong open redirect cho ?redirect= (frontend-design §4.5).

const BASE = 'http://envirowatch.invalid';
const AUTH_PAGES = new Set(['/login', '/register']);

/** Tra ve duong dan an toan trong ung dung, hoac `null`. */
export function safeRedirect(raw: string | null | undefined): string | null {
  if (typeof raw !== 'string' || !raw.startsWith('/') || raw.startsWith('//')) {
    return null;
  }

  // Trinh duyet xem `\` nhu `/` va bo tab / xuong dong trong URL, nen "/\evil" va "/\t/evil" thanh "//evil".
  if (/[\\\u0000-\u001f\u007f]/.test(raw)) {
    return null;
  }

  let url: URL;
  try {
    url = new URL(raw, BASE);
  } catch {
    return null;
  }

  // Phai kiem SAU khi chuan hoa: "/.//evil" va "/a/..//evil" co pathname "//evil", tuc mot origin khac.
  if (url.origin !== BASE || url.pathname.startsWith('//')) {
    return null;
  }

  // Khong duong dan nao cua ung dung co "/" hay "\" ma hoa; lop nao do giai ma mot lan la thanh "//evil".
  if (/%(?:2f|5c)/i.test(url.pathname)) {
    return null;
  }

  // Router mac dinh khong phan biet hoa thuong; bo "/" cuoi de "/login/" cung bi chan. Dua ve day se lap vong sau khi dang nhap.
  const path = url.pathname.toLowerCase().replace(/\/+$/, '');
  if (AUTH_PAGES.has(path)) {
    return null;
  }

  return url.pathname + url.search + url.hash;
}
