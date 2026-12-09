import { useEffect, useRef, useState } from 'react';
import { t, type Locale } from './i18n';

interface Detector { detect(v: HTMLVideoElement): Promise<{ rawValue: string }[]> }
type DetectorCtor = new (o: { formats: string[] }) => Detector;

/** The device id carried by a QR label (`<server>/?device=<id>`), or null for any other code. */
export const deviceOfCode = (raw: string): string | null => {
  try { const id = new URL(raw).searchParams.get('device'); return id && /^[0-9a-f-]{36}$/i.test(id) ? id : null; } catch { return null; }
};

/** Reads a device QR label with the camera (where the browser can: Chrome and Edge on Android and desktop). Nothing leaves the phone. */
export function Scan({ locale, onDevice, onClose }: { locale: Locale; onDevice: (id: string) => boolean; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const video = useRef<HTMLVideoElement>(null);
  const [msg, setMsg] = useState('');
  const ctor = (window as unknown as { BarcodeDetector?: DetectorCtor }).BarcodeDetector;

  useEffect(() => {
    if (!ctor || !navigator.mediaDevices?.getUserMedia) return;
    let stop = false; let stream: MediaStream | null = null; let timer = 0;
    const det = new ctor({ formats: ['qr_code'] });
    navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }).then((s) => {
      if (stop) { s.getTracks().forEach((x) => x.stop()); return; }
      stream = s;
      const v = video.current!; v.srcObject = s; void v.play();
      const tick = async () => {
        if (stop) return;
        try {
          for (const c of await det.detect(v)) {
            const id = deviceOfCode(c.rawValue);
            if (id) { if (onDevice(id)) { onClose(); return; } setMsg(L('sc.unknown')); }
          }
        } catch { /* a frame that cannot be read is skipped */ }
        timer = window.setTimeout(tick, 300);
      };
      void tick();
    }).catch(() => setMsg(L('sc.denied')));
    return () => { stop = true; clearTimeout(timer); stream?.getTracks().forEach((x) => x.stop()); };
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <div className="overlay" role="dialog" aria-label={L('sc.title')}>
      <div className="dialog">
        <h3>{L('sc.title')}</h3>
        {ctor ? <video ref={video} muted playsInline style={{ width: '100%', borderRadius: 8, background: '#000' }} /> : <p className="hint">{L('sc.unsupported')}</p>}
        {msg && <div className="error" role="alert">{msg}</div>}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
