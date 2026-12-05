import { useState } from 'react';
import { detectLocale, locales, t, type Locale } from './i18n';

const menus = ['menu.file', 'menu.edit', 'menu.view', 'menu.tools', 'menu.help'];
const tabs = ['tab.details', 'tab.history', 'tab.documents', 'tab.audit'];

export function App() {
  const [tab, setTab] = useState(tabs[0]);
  const [locale, setLocale] = useState<Locale>(() => detectLocale(navigator.language));
  return (
    <div className="shell">
      <nav className="menubar">{menus.map((m) => <span key={m}>{t(m, locale)}</span>)}
        <select aria-label={t('lang.label', locale)} value={locale} onChange={(e) => setLocale(e.target.value as Locale)} style={{ marginLeft: 'auto' }}>
          {locales.map((l) => <option key={l} value={l}>{l}</option>)}
        </select>
      </nav>
      <div className="toolbar" />
      <div className="main">
        <aside className="tree"><strong>{t('tree.title', locale)}</strong></aside>
        <section className="right">
          <div className="list" />
          <div className="tabs" role="tablist">
            {tabs.map((k) => (
              <button key={k} role="tab" aria-selected={tab === k} onClick={() => setTab(k)}>{t(k, locale)}</button>
            ))}
          </div>
          <div className="detail" />
        </section>
      </div>
      <footer className="status">{t('status.ready', locale)}</footer>
    </div>
  );
}
