import { useEffect, useRef, type ReactNode } from 'react';

/** A drop-down menu of the menu bar. It closes after a choice, on a click elsewhere and with Escape. */
export function Menu({ label, children, className }: { label: string; children: ReactNode; className?: string }) {
  const ref = useRef<HTMLDetailsElement>(null);
  useEffect(() => {
    const close = (e: Event) => { const d = ref.current; if (d?.open && !(e.target instanceof Node && d.contains(e.target))) d.open = false; };
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape' && ref.current) ref.current.open = false; };
    document.addEventListener('pointerdown', close);
    document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('pointerdown', close); document.removeEventListener('keydown', esc); };
  }, []);
  return (
    <details className={`menu${className ? ` ${className}` : ''}`} ref={ref} onClick={(e) => { if ((e.target as HTMLElement).closest('button:not(:disabled)') && ref.current) ref.current.open = false; }}>
      <summary>{label}</summary>
      <div className="menu-items" role="menu">{children}</div>
    </details>
  );
}

export const MenuItem = ({ onClick, disabled, children }: { onClick: () => void; disabled?: boolean; children: ReactNode }) => (
  <button type="button" role="menuitem" className="menu-item" onClick={onClick} disabled={disabled}>{children}</button>
);
export const MenuSep = () => <hr className="menu-sep" />;
