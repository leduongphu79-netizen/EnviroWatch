// Quy tac quet ma nguon (frontend-design §6.2, §3.2, §4.2). Tach khoi test de co the kiem chinh quy tac bang ca doi chung.

export interface Violation {
  file: string;
  rule: string;
}

interface Rule {
  name: string;
  pattern: RegExp;
  /** File duoc phep. */
  allowedIn?: readonly string[];
  /** Chi ap cho file khop. */
  appliesTo?: RegExp;
}

export const RULES: readonly Rule[] = [
  { name: 'v-html', pattern: /\bv-html\b/ },
  { name: 'innerHTML', pattern: /\.innerHTML\b/ },
  { name: 'outerHTML', pattern: /\.outerHTML\b/ },
  { name: 'insertAdjacentHTML', pattern: /\binsertAdjacentHTML\b/ },
  { name: 'document.write', pattern: /\bdocument\.write(?:ln)?\b/ },
  { name: 'eval', pattern: /\beval\s*\(/ },
  { name: 'new Function', pattern: /\bnew\s+Function\s*\(/ },
  { name: 'string html into Leaflet', pattern: /\bhtml:\s*[`'"]|\.bind(?:Popup|Tooltip)\(\s*[`'"]|\.setPopupContent\(\s*[`'"]/ },
  { name: 'console output', pattern: /\bconsole\s*\.\s*(?:log|info|warn|error|debug)\b/ },
  { name: 'fetch outside client', pattern: /\bfetch\s*\(/, allowedIn: ['/src/api/client.ts'] },
  { name: 'refresh path outside refresh', pattern: /(?<!\.)\/auth\/refresh\b/, allowedIn: ['/src/auth/refresh.ts'] },
  { name: 'static style attribute', pattern: /(^|\s)style\s*=\s*"/m, appliesTo: /\.vue$/ },
  { name: 'vue import in framework-free core', pattern: /from\s+['"]vue['"]/, appliesTo: /^\/src\/(auth|api|ratelimit|data|chart|map|notifications)\// },
];

export function scanSource(file: string, source: string): Violation[] {
  const found: Violation[] = [];
  for (const rule of RULES) {
    if (rule.appliesTo !== undefined && !rule.appliesTo.test(file)) {
      continue;
    }

    if (rule.allowedIn?.includes(file)) {
      continue;
    }

    if (rule.pattern.test(source)) {
      found.push({ file, rule: rule.name });
    }
  }

  return found;
}
