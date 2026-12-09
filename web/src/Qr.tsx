import qrcode from 'qrcode-generator';

/** QR code drawn locally (no service, no Internet) as an SVG. */
export function Qr({ text, size = 160, label }: { text: string; size?: number; label?: string }) {
  const q = qrcode(0, 'M');
  q.addData(text);
  q.make();
  const n = q.getModuleCount();
  const cells: string[] = [];
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (q.isDark(y, x)) cells.push(`M${x + 4},${y + 4}h1v1h-1z`);
  return (
    <svg role="img" aria-label={label ?? text} width={size} height={size} viewBox={`0 0 ${n + 8} ${n + 8}`} shapeRendering="crispEdges">
      <rect width="100%" height="100%" fill="#fff" />
      <path d={cells.join('')} fill="#000" />
    </svg>
  );
}
