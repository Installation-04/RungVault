import { useEffect, useMemo, useRef, useState } from 'react';
import { pages, render } from './docsLib';
import { t, type Locale } from './i18n';

/** The documentation (the project wiki), bundled in the application: it reads offline. */
export function Docs({ locale, onClose }: { locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [id, setId] = useState('Home');
  const [hash, setHash] = useState('');
  const [q, setQ] = useState('');
  const body = useRef<HTMLDivElement>(null);
  const page = pages.find((p) => p.id === id) ?? pages[0];
  const html = useMemo(() => render(page.text), [page]);
  const shown = q.trim().length < 2 ? pages : pages.filter((p) => (p.title + '\n' + p.text).toLowerCase().includes(q.trim().toLowerCase()));

  useEffect(() => {
    const el = hash ? body.current?.querySelector(`[id="${CSS.escape(hash)}"]`) : null;
    if (el) el.scrollIntoView(); else if (body.current) body.current.scrollTop = 0;
  }, [html, hash]);

  const click = (e: React.MouseEvent) => {
    const a = (e.target as HTMLElement).closest('a');
    if (!a) return;
    const doc = a.getAttribute('data-doc'); const h = a.getAttribute('data-hash');
    if (doc) { e.preventDefault(); setId(doc); setHash(h ?? ''); }
    else if (h !== null) { e.preventDefault(); setHash(''); setTimeout(() => setHash(h), 0); }
  };

  return (
    <div className="overlay" role="dialog" aria-label={L('doc.title')}>
      <div className="dialog docs">
        <aside>
          <h3>{L('doc.title')}</h3>
          <input type="search" aria-label={L('doc.search')} placeholder={L('doc.search')} value={q} onChange={(e) => setQ(e.target.value)} />
          <nav>{shown.map((p) => <button key={p.id} className={p.id === page.id ? 'link cur' : 'link'} onClick={() => { setId(p.id); setHash(''); }}>{p.title}</button>)}</nav>
          {shown.length === 0 && <p className="hint">{L('ov.none')}</p>}
          {locale !== 'en' && <p className="hint">{L('doc.english')}</p>}
        </aside>
        <div className="docs-body">
          <div className="doc" ref={body} onClick={click} dangerouslySetInnerHTML={{ __html: html }} />
          <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
        </div>
      </div>
    </div>
  );
}
