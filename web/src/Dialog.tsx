import { useState, type ReactNode } from 'react';
import { errorText } from './errors';
import { t, type Locale } from './i18n';

export interface Field { key: string; label: string; type?: 'text' | 'select' | 'file' | 'number'; options?: string[]; optionLabel?: (o: string) => string; required?: boolean }

export function Dialog({ title, fields, locale, initial, onCancel, onSubmit }: {
  title: string; fields: Field[]; locale: Locale; initial?: Record<string, string>; onCancel: () => void;
  onSubmit: (v: Record<string, string>, file?: File) => Promise<void>;
}) {
  const [values, setValues] = useState<Record<string, string>>(initial ?? {});
  const [file, setFile] = useState<File>();
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true); setErr('');
    try { await onSubmit(values, file); } catch (x) { setErr(errorText(x, locale)); setBusy(false); }
  };
  const input = (f: Field): ReactNode => {
    if (f.type === 'file') return <input type="file" required onChange={(e) => setFile(e.target.files?.[0])} />;
    if (f.type === 'select')
      return (
        <select value={values[f.key] ?? f.options![0]} onChange={(e) => setValues({ ...values, [f.key]: e.target.value })}>
          {f.options!.map((o) => <option key={o} value={o}>{f.optionLabel ? f.optionLabel(o) : t(`type.${o}`, locale)}</option>)}
        </select>
      );
    return <input type={f.type ?? 'text'} required={f.required} autoFocus={f === undefined} value={values[f.key] ?? ''} onChange={(e) => setValues({ ...values, [f.key]: e.target.value })} />;
  };
  return (
    <div className="overlay" role="dialog" aria-label={title}>
      <form className="dialog" onSubmit={submit}>
        <h3>{title}</h3>
        {fields.map((f) => <label key={f.key}>{f.label}{input(f)}</label>)}
        {err && <div className="error">{err}</div>}
        <div className="buttons">
          <button type="button" onClick={onCancel}>{t('dlg.cancel', locale)}</button>
          <button type="submit" disabled={busy}>{t('dlg.ok', locale)}</button>
        </div>
      </form>
    </div>
  );
}
