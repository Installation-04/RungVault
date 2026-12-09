import { Qr } from './Qr';
import { t, type Locale } from './i18n';
import type { TreeClient } from './api';

/** Printable labels with a QR code per device. Scanning one opens this server on that device (the person signs in as usual). */
export function Labels({ locale, tree, panelId, onClose }: { locale: Locale; tree: TreeClient[]; panelId: string; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const rows = tree.flatMap((c) => c.sites.flatMap((s) => s.panels.filter((p) => p.id === panelId).flatMap((p) => p.equipment.map((e) => ({ e, c, s, p })))));
  const url = (id: string) => `${location.origin}/?device=${id}`;
  return (
    <div className="overlay labels" role="dialog" aria-label={L('lb.title')}>
      <div className="dialog wide">
        <h3 className="no-print">{L('lb.title')}</h3>
        <p className="hint no-print">{L('lb.help')}</p>
        <div className="label-sheet">
          {rows.map(({ e, c, s, p }) => (
            <div key={e.id} className="label"><Qr text={url(e.id)} size={110} label={e.name} /><div><strong>{e.name}</strong><br /><small>{c.name} / {s.name} / {p.name}</small></div></div>))}
        </div>
        {rows.length === 0 && <p className="hint">{L('ov.none')}</p>}
        <div className="buttons no-print"><button onClick={() => window.print()}>{L('rp.print')}</button><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
