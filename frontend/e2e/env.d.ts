// Du an khong co @types/node (khong nam trong danh sach package da duyet): khai bao dung phan e2e dung.
declare const process: { env: Record<string, string | undefined> };

declare module 'node:child_process' {
  export function execFileSync(file: string, args: readonly string[], options?: { cwd?: string; stdio?: 'pipe' | 'inherit' | 'ignore' }): unknown;
  export function execFile(file: string, args: readonly string[], options: { env?: Record<string, string | undefined> }, callback: (error: Error | null, stdout: string, stderr: string) => void): unknown;
}
