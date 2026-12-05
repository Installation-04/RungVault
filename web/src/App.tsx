import { useState } from 'react';
import { t } from './i18n';

const menus = ['menu.file', 'menu.edit', 'menu.view', 'menu.tools', 'menu.help'];
const tabs = ['tab.details', 'tab.history', 'tab.documents', 'tab.audit'];

export function App() {
  const [tab, setTab] = useState(tabs[0]);
  return (
    <div className="shell">
      <nav className="menubar">{menus.map((m) => <span key={m}>{t(m)}</span>)}</nav>
      <div className="toolbar" />
      <div className="main">
        <aside className="tree"><strong>{t('tree.title')}</strong></aside>
        <section className="right">
          <div className="list" />
          <div className="tabs" role="tablist">
            {tabs.map((k) => (
              <button key={k} role="tab" aria-selected={tab === k} onClick={() => setTab(k)}>{t(k)}</button>
            ))}
          </div>
          <div className="detail" />
        </section>
      </div>
      <footer className="status">{t('status.ready')}</footer>
    </div>
  );
}
