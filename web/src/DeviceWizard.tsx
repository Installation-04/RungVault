import { useEffect, useMemo, useState } from 'react';
import { isIPv4, isMask, makersFor, modelsFor, sameSubnet, softwareFor } from './catalog';
import { t, type Locale } from './i18n';

const types = ['plc', 'hmi', 'drive', 'instrument', 'managed_switch', 'other'];
const steps = ['wz.step.identity', 'wz.step.make', 'wz.step.software', 'wz.step.network', 'wz.step.review'] as const;
const keys = ['name', 'type', 'manufacturer', 'model', 'catalogNumber', 'serialNumber', 'firmware', 'requiredSoftware', 'requiredSoftwareVersion', 'ipAddress', 'subnetMask', 'gateway', 'vlan', 'notes'] as const;

/**
 * Step-by-step creation (or edit) of a device. Manufacturer, model and software are drop-down suggestions that also accept free text,
 * so an unlisted product is never blocked. The network step checks the address, the mask and the gateway before the summary.
 */
export function DeviceWizard({ locale, edit, initial, ipClashes, onSubmit, onCancel }: {
  locale: Locale; edit: boolean; initial?: Record<string, string>;
  /** Devices of the same site that already use this address (asked of the server; the check never blocks the wizard). */
  ipClashes?: (ip: string) => Promise<string[]>;
  onSubmit: (v: Record<string, string>) => Promise<void>; onCancel: () => void;
}) {
  const L = (k: string) => t(k, locale);
  const [step, setStep] = useState(0);
  const [v, setV] = useState<Record<string, string>>(() => ({ type: 'plc', ...Object.fromEntries(keys.map((k) => [k, initial?.[k] ?? ''])), ...(initial?.type ? {} : { type: 'plc' }) }));
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [clash, setClash] = useState<string[]>([]);
  useEffect(() => {
    const ip = v.ipAddress.trim();
    if (!ipClashes || !isIPv4(ip)) { setClash([]); return; }
    const h = setTimeout(() => { ipClashes(ip).then(setClash).catch(() => setClash([])); }, 300);
    return () => clearTimeout(h);
  }, [v.ipAddress, ipClashes]);
  const set = (k: string, val: string) => setV((p) => ({ ...p, [k]: val }));
  const typeLabel = (k: string) => { const s = L(`type.${k}`); return s === `type.${k}` ? k : s; };

  const makerList = useMemo(() => makersFor(v.type), [v.type]);
  const modelList = useMemo(() => modelsFor(v.manufacturer, v.type), [v.manufacturer, v.type]);
  const softList = useMemo(() => softwareFor(v.manufacturer, v.type), [v.manufacturer, v.type]);
  const versions = softList.find((s) => s.name.toLowerCase() === v.requiredSoftware.trim().toLowerCase())?.versions ?? [];

  const problem = (s: number): string => {
    if (s === 0 && !v.name.trim()) return L('wz.nameRequired');
    if (s === 3) {
      if (v.ipAddress && !isIPv4(v.ipAddress)) return L('wz.ipInvalid');
      if (v.subnetMask && !isMask(v.subnetMask)) return L('wz.maskInvalid');
      if (v.gateway && !isIPv4(v.gateway)) return L('wz.gwInvalid');
      if (v.gateway && v.ipAddress && v.subnetMask && !sameSubnet(v.ipAddress, v.subnetMask, v.gateway)) return L('wz.gwOutside');
      if (v.vlan && !(Number(v.vlan) >= 1 && Number(v.vlan) <= 4094)) return L('wz.vlanInvalid');
    }
    return '';
  };
  const next = () => { const p = problem(step); setErr(p); if (!p) setStep(step + 1); };
  const back = () => { setErr(''); setStep(step - 1); };
  const submit = async () => {
    for (let s = 0; s < steps.length - 1; s++) { const p = problem(s); if (p) { setErr(p); setStep(s); return; } }
    if (edit && !(v.reason ?? '').trim()) { setErr(L('dlg.reasonRequired')); return; }
    setBusy(true);
    try { await onSubmit({ ...v, name: v.name.trim(), reason: (v.reason ?? '').trim() }); } catch (x) { setErr((x as Error).message); setBusy(false); }
  };
  const finish = async (e: React.FormEvent) => {
    e.preventDefault();
    if (step < steps.length - 1) { next(); return; }
    await submit();
  };
  /** Only the name is required, so the later steps can be skipped. When editing, the reason is asked on the last step. */
  const skipAhead = async () => {
    for (let s = 0; s < steps.length - 1; s++) { const p = problem(s); if (p) { setErr(p); setStep(s); return; } }
    if (edit) { setErr(''); setStep(steps.length - 1); } else await submit();
  };

  const field = (k: string, label: string, opts: { list?: string[]; type?: string; hint?: string; required?: boolean } = {}) => (
    <label>{label}
      <input value={v[k]} onChange={(e) => set(k, e.target.value)} list={opts.list ? `wz-${k}` : undefined} type={opts.type ?? 'text'} required={opts.required} autoComplete="off" />
      {opts.list && <datalist id={`wz-${k}`}>{opts.list.map((o) => <option key={o} value={o} />)}</datalist>}
      {opts.hint && <small className="hint">{opts.hint}</small>}
    </label>
  );

  return (
    <div className="overlay" role="dialog" aria-label={L(edit ? 'dlg.editEquipment' : 'dlg.newEquipment')}>
      <form className="dialog wizard" onSubmit={finish}>
        <h3>{L(edit ? 'dlg.editEquipment' : 'dlg.newEquipment')}</h3>
        <ol className="steps" aria-label={L('wz.steps')}>
          {steps.map((s, i) => <li key={s} className={i === step ? 'cur' : i < step ? 'done' : ''} aria-current={i === step ? 'step' : undefined}>{L(s)}</li>)}
        </ol>
        {step === 0 && <>
          {field('name', L('dlg.name'), { required: true })}
          <label>{L('dlg.type')}
            <select value={v.type} onChange={(e) => set('type', e.target.value)}>{types.map((k) => <option key={k} value={k}>{typeLabel(k)}</option>)}</select>
          </label>
        </>}
        {step === 1 && <>
          {field('manufacturer', L('f.manufacturer'), { list: makerList, hint: L('wz.pickOrType') })}
          {field('model', L('f.model'), { list: modelList, hint: L('wz.modelHint') })}
          {field('catalogNumber', L('f.catalogNumber'), { hint: L('wz.catalogHint') })}
          {field('serialNumber', L('f.serialNumber'))}
        </>}
        {step === 2 && <>
          {field('requiredSoftware', L('f.requiredSoftware'), { list: softList.map((s) => s.name), hint: L('wz.pickOrType') })}
          {field('requiredSoftwareVersion', L('f.requiredSoftwareVersion'), { list: versions })}
          {field('firmware', L('f.firmware'), { hint: L('wz.firmwareHint') })}
        </>}
        {step === 3 && <>
          {field('ipAddress', L('f.ipAddress'), { hint: '192.168.1.10' })}
          {clash.length > 0 && <div className="warning" role="status">⚠ {L('wz.ipClash').replace('{names}', clash.join(', '))}</div>}
          {field('subnetMask', L('f.subnetMask'), { list: ['255.255.255.0', '255.255.0.0', '255.255.255.128', '255.255.255.192', '255.255.254.0'] })}
          {field('gateway', L('f.gateway'))}
          {field('vlan', L('f.vlan'), { type: 'number' })}
          <label>{L('f.notes')}<textarea value={v.notes} onChange={(e) => set('notes', e.target.value)} rows={3} /></label>
        </>}
        {step === 4 && (
          <dl className="review">
            {[['dlg.name', v.name], ['dlg.type', typeLabel(v.type)], ...keys.filter((k) => !['name', 'type'].includes(k)).map((k) => [`f.${k}`, v[k]])].filter(([, val]) => val).map(([k, val]) => (
              <div key={k}><dt>{L(k)}</dt><dd>{val}</dd></div>))}
          </dl>
        )}
        {step === 4 && edit && <label>{L('dlg.reason')}<textarea value={v.reason ?? ''} onChange={(e) => set('reason', e.target.value)} rows={2} required /></label>}
        {err && <div className="error" role="alert">{err}</div>}
        <div className="buttons">
          <button type="button" onClick={onCancel}>{L('dlg.cancel')}</button>
          {step > 0 && <button type="button" onClick={back}>{L('wz.back')}</button>}
          {step < steps.length - 1 && <button type="button" onClick={skipAhead} disabled={busy || !v.name.trim()}>{L(edit ? 'wz.toReview' : 'wz.createNow')}</button>}
          {step < steps.length - 1
            ? <button type="submit">{L('wz.next')}</button>
            : <button type="submit" disabled={busy}>{L(edit ? 'wz.save' : 'wz.create')}</button>}
        </div>
      </form>
    </div>
  );
}
