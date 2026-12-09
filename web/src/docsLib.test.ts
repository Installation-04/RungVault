// @vitest-environment jsdom
import { describe, expect, it } from 'vitest';
import { classifyLink, pages, render, slug, titleOf } from './docsLib';

describe('documentation bundled in the application', () => {
  it('contains the wiki pages, the home page first', () => {
    expect(pages[0].id).toBe('Home');
    for (const id of ['User-guide', 'Installation', 'Security', 'Configuration']) expect(pages.some((p) => p.id === id)).toBe(true);
    expect(pages.every((p) => p.title.length > 0 && p.text.length > 0)).toBe(true);
  });
  it('reads a title and builds GitHub-style anchors', () => {
    expect(titleOf('intro\n# My page\n', 'x')).toBe('My page');
    expect(slug('Directory sign-in (LDAP / Active Directory)')).toBe('directory-sign-in-ldap--active-directory');
  });
  it('keeps links to wiki pages inside the application and sends other files to the project site', () => {
    expect(classifyLink('Sync.md')).toEqual({ kind: 'page', id: 'Sync', hash: '' });
    expect(classifyLink('Security.md#two-step-verification')).toEqual({ kind: 'page', id: 'Security', hash: 'two-step-verification' });
    expect(classifyLink('#reasons')).toEqual({ kind: 'anchor', hash: 'reasons' });
    expect(classifyLink('../../SECURITY.md')).toMatchObject({ kind: 'external', url: expect.stringContaining('/blob/main/SECURITY.md') });
    expect(classifyLink('https://example.test/x')).toEqual({ kind: 'external', url: 'https://example.test/x' });
  });
  it('renders every page without script, with the screenshots served from the bundle and working internal links', () => {
    for (const p of pages) {
      const html = render(p.text);
      expect(html).not.toMatch(/<script/i);
      expect(html).not.toMatch(/src="images\//); // screenshots point at bundled files
    }
    const home = render(pages[0].text);
    expect(home).toContain('data-doc="User-guide"');
    const guide = render(pages.find((p) => p.id === 'User-guide')!.text);
    expect(guide).toMatch(/<img [^>]*src="[^"]+\.png"/);
    expect(render('<script>alert(1)</script>')).not.toContain('<script');
    expect(render('[x](javascript:alert(1))')).not.toContain('javascript:');
  });
});
