import { describe, expect, it } from 'vitest';
import compose from '../../../docker-compose.yml?raw';
import envExample from '../../../.env.example?raw';
import dockerfile from '../../Dockerfile?raw';
import defaultConf from '../../nginx/default.conf?raw';
import securityHeaders from '../../nginx/security-headers.conf?raw';

const instructions = dockerfile.split(/\r?\n/).filter(line => line !== '' && !line.startsWith('#'));

function directive(name: string): string {
  const line = securityHeaders.split(/\r?\n/).find(l => l.startsWith(`add_header ${name} `));
  expect(line, name).toBeDefined();
  return /"([^"]*)"/.exec(line!)![1]!;
}

function frontendService(): string {
  const lines = compose.split(/\r?\n/);
  const start = lines.indexOf('  frontend:');
  expect(start).toBeGreaterThan(0);
  const rest = lines.slice(start + 1);
  const end = rest.findIndex(line => /^\S/.test(line) || /^ {2}\S/.test(line));
  return rest.slice(0, end).join('\n');
}

describe('Dockerfile', () => {
  it('copies only specific paths', () => {
    const copies = instructions.filter(line => line.startsWith('COPY'));

    expect(copies.length).toBeGreaterThan(3);
    for (const copy of copies) {
      expect(copy).not.toMatch(/COPY\s+\.\s/);
      expect(copy).not.toMatch(/COPY\s+frontend\/?\s/);
      expect(copy).not.toContain('.env');
    }
  });

  it('pins both base images to exact version tags', () => {
    const images = instructions.filter(line => line.startsWith('FROM')).map(line => line.split(/\s+/)[1]!);

    expect(images).toEqual(['node:24.16.0-alpine3.24', 'nginxinc/nginx-unprivileged:1.30.6-alpine3.24']);
  });

  it('runs as a non-root user on port 8080', () => {
    expect(instructions).toContain('USER 101');
    expect(instructions).toContain('EXPOSE 8080');
  });

  it('declares VITE_API_BASE_URL exactly once, as the single source', () => {
    expect(instructions.filter(line => line.startsWith('ARG'))).toEqual(['ARG VITE_API_BASE_URL=http://localhost:5000']);
    expect(dockerfile).toContain('s|__API_ORIGIN__|${VITE_API_BASE_URL}|g');
  });

  it('refuses a value that is not an origin', () => {
    expect(dockerfile).toContain("grep -Eq '^https?://[A-Za-z0-9.-]+(:[0-9]+)?$'");
  });

  it('installs without running package scripts', () => {
    expect(dockerfile).toContain('npm ci --ignore-scripts');
  });

  it('builds before rendering, and ships only built files', () => {
    const runtime = instructions.slice(instructions.findIndex(line => line.includes('AS runtime')));

    expect(runtime.filter(line => line.startsWith('COPY')).every(line => line.startsWith('COPY --from=build'))).toBe(true);
  });
});

describe('nginx security headers', () => {
  it('sets exactly the CSP of the design', () => {
    expect(directive('Content-Security-Policy')).toBe(
      "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data: https://tile.openstreetmap.org; connect-src __API_ORIGIN__; font-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
    );
  });

  function cspSources(): Map<string, string[]> {
    return new Map(
      directive('Content-Security-Policy')
        .split(';')
        .map(part => part.trim().split(/\s+/))
        .map(([name, ...sources]) => [name!, sources] as const),
    );
  }

  it('allows data: images and OSM tiles, and no broad image source', () => {
    const sources = cspSources().get('img-src')!;

    expect(sources).toEqual(["'self'", 'data:', 'https://tile.openstreetmap.org']);
    expect(sources).not.toContain('https:');
    expect(sources).not.toContain('http:');
    expect(sources).not.toContain('*');
  });

  it('allows data: only in img-src, and leaves every other directive as designed', () => {
    const others = new Map([...cspSources()].filter(([name]) => name !== 'img-src'));

    expect(Object.fromEntries(others)).toEqual({
      'default-src': ["'none'"],
      'script-src': ["'self'"],
      'style-src': ["'self'"],
      'connect-src': ['__API_ORIGIN__'],
      'font-src': ["'self'"],
      'manifest-src': ["'self'"],
      'base-uri': ["'none'"],
      'form-action': ["'none'"],
      'frame-ancestors': ["'none'"],
    });
  });

  it('has no unsafe source', () => {
    expect(securityHeaders).not.toContain('unsafe-');
  });

  it('keeps a Referrer-Policy that still sends a Referer to OSM', () => {
    expect(directive('Referrer-Policy')).toBe('strict-origin-when-cross-origin');
  });

  it('sets the other headers', () => {
    expect(directive('X-Content-Type-Options')).toBe('nosniff');
    expect(directive('X-Frame-Options')).toBe('DENY');
  });

  it('sends them on error responses too', () => {
    for (const line of securityHeaders.split(/\r?\n/).filter(l => l.startsWith('add_header'))) {
      expect(line.trimEnd().endsWith('always;')).toBe(true);
    }
  });
});

describe('nginx server', () => {
  const locations = defaultConf.split(/\n\s*location /).slice(1);

  it('listens on 8080 without a version banner', () => {
    expect(defaultConf).toMatch(/listen 8080;/);
    expect(defaultConf).toMatch(/server_tokens off;/);
  });

  it('compresses text assets, with Vary so caches keep both forms', () => {
    expect(defaultConf).toMatch(/^\s*gzip on;/m);
    expect(defaultConf).toMatch(/^\s*gzip_vary on;/m);
    expect(defaultConf).toMatch(/^\s*gzip_min_length \d+;/m);
    const types = /gzip_types ([^;]+);/.exec(defaultConf)![1]!.split(/\s+/);
    for (const type of ['text/css', 'application/javascript', 'application/json', 'image/svg+xml']) {
      expect(types).toContain(type);
    }

    // Luon duoc nen khi gzip on; liet ke lai se bi nginx canh bao.
    expect(types).not.toContain('text/html');
  });

  it('includes the security headers in every location, since add_header is not inherited', () => {
    expect(locations).toHaveLength(3);
    for (const location of locations) {
      expect(location).toContain('include /etc/nginx/security-headers.conf;');
    }
  });

  it('answers /health with 200', () => {
    expect(locations.find(l => l.startsWith('= /health'))).toContain('return 200');
  });

  it('falls back to index.html, never caching it', () => {
    const root = locations.find(l => l.startsWith('/ {'))!;

    expect(root).toContain('try_files $uri /index.html;');
    expect(root).toContain('Cache-Control "no-cache"');
  });

  it('caches hashed assets forever and does not fall back for them', () => {
    const assets = locations.find(l => l.startsWith('/assets/'))!;

    expect(assets).toContain('immutable');
    expect(assets).toContain('try_files $uri =404;');
  });
});

describe('compose', () => {
  it('publishes the configurable port onto 8080', () => {
    expect(frontendService()).toContain('- "${FRONTEND_PORT:-5173}:8080"');
  });

  it('builds from the repo root with the shared origin argument', () => {
    const service = frontendService();

    expect(service).toContain('context: .');
    expect(service).toContain('dockerfile: frontend/Dockerfile');
    expect(service).toContain('VITE_API_BASE_URL: ${FRONTEND_API_ORIGIN:-http://localhost:5000}');
  });

  it('gives the frontend no secret', () => {
    const service = frontendService();

    expect(service).not.toMatch(/JWT|INTERNAL|POSTGRES|PASSWORD|WAQI/);
    expect(service).not.toContain('env_file');
  });

  it('leaves the Gateway CORS default matching the frontend port', () => {
    expect(compose).toContain('${GATEWAY_CORS_ORIGIN:-http://localhost:5173}');
  });
});

describe('.env.example', () => {
  it('names the new settings with public values only', () => {
    expect(envExample).toMatch(/^FRONTEND_PORT=5173\r?$/m);
    expect(envExample).toMatch(/^FRONTEND_API_ORIGIN=http:\/\/localhost:5000\r?$/m);
  });
});
