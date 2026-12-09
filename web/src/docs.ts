import DOMPurify from 'dompurify';
import { marked } from 'marked';

// The wiki is part of the application: the pages and their screenshots are bundled at build time, so the documentation reads the same
// with no Internet access.
const sources = import.meta.glob('../../docs/wiki/*.md', { query: '?raw', import: 'default', eager: true }) as Record<string, string>;
const images = import.meta.glob('../../docs/wiki/images/*', { query: '?url', import: 'default', eager: true }) as Record<string, string>;

export interface DocPage { id: string; title: string; text: string }

const ORDER = ['Home', 'User-guide', 'Installation', 'Concepts', 'Configuration', 'Backup-and-restore', 'Review-and-handover', 'Sync', 'Licensing', 'Security', 'HTTPS', 'FAQ'];
export const GITHUB_BASE = 'https://github.com/Installation-04/RungVault/blob/main/docs/wiki/';

export const titleOf = (text: string, fallback: string): string => /^#\s+(.+)$/m.exec(text)?.[1].trim() ?? fallback;

export const pages: DocPage[] = Object.entries(sources)
  .map(([path, text]) => { const id = path.slice(path.lastIndexOf('/') + 1).replace(/\.md$/, ''); return { id, title: titleOf(text, id), text }; })
  .sort((a, b) => { const ia = ORDER.indexOf(a.id), ib = ORDER.indexOf(b.id); return (ia < 0 ? 99 : ia) - (ib < 0 ? 99 : ib) || a.title.localeCompare(b.title); });

/** The anchor GitHub gives a heading (the links of the pages were written for it). */
export const slug = (s: string): string => s.toLowerCase().trim().replace(/[^\p{L}\p{N}\s-]/gu, '').replace(/\s/g, '-');

/** Where a link of a page leads: another page of the wiki, a place on the page, or (for files outside the wiki) the project site. */
export function classifyLink(href: string): { kind: 'page'; id: string; hash: string } | { kind: 'anchor'; hash: string } | { kind: 'external'; url: string } {
  if (href.startsWith('#')) return { kind: 'anchor', hash: href.slice(1) };
  if (/^https?:\/\//i.test(href)) return { kind: 'external', url: href };
  const url = new URL(href, GITHUB_BASE);
  const m = /\/docs\/wiki\/([^/]+)\.md$/.exec(url.pathname);
  if (m && url.pathname.startsWith('/Installation-04/RungVault/blob/main/docs/wiki/')) return { kind: 'page', id: m[1], hash: url.hash.slice(1) };
  return { kind: 'external', url: url.href };
}

export function render(markdown: string): string {
  const clean = DOMPurify.sanitize(marked.parse(markdown, { gfm: true, async: false }) as string);
  const doc = new DOMParser().parseFromString(clean, 'text/html');
  const seen = new Map<string, number>();
  doc.querySelectorAll('h1,h2,h3,h4,h5,h6').forEach((h) => {
    const base = slug(h.textContent ?? ''); const n = seen.get(base) ?? 0; seen.set(base, n + 1);
    h.id = n ? `${base}-${n}` : base;
  });
  doc.querySelectorAll('a[href]').forEach((a) => {
    const link = classifyLink(a.getAttribute('href') ?? '');
    if (link.kind === 'page') { a.setAttribute('href', `#${link.id}`); a.setAttribute('data-doc', link.id); if (link.hash) a.setAttribute('data-hash', link.hash); }
    else if (link.kind === 'anchor') a.setAttribute('data-hash', link.hash);
    else { a.setAttribute('href', link.url); a.setAttribute('target', '_blank'); a.setAttribute('rel', 'noopener noreferrer'); }
  });
  doc.querySelectorAll('img').forEach((img) => {
    const name = (img.getAttribute('src') ?? '').replace(/^\.?\/?images\//, '');
    const url = images[`../../docs/wiki/images/${name}`];
    if (url) { img.setAttribute('src', url); img.setAttribute('loading', 'lazy'); } else img.remove();
  });
  return doc.body.innerHTML;
}
