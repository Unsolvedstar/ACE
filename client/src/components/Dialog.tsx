import type { ReactNode } from "react";
import { createPortal } from "react-dom";

/** Covers the screen. It is attached to the page itself: cards move a little while the mouse is over them, and
 * inside something that moves, "fixed" means there instead of on the screen. */
export function Overlay({ children, className }: { children: ReactNode; className: string }) {
  return createPortal(<div className={`fixed inset-0 z-[90] flex ${className}`}>{children}</div>, document.body);
}

interface DialogProps {
  title: string;
  children: ReactNode;
  /** How wide it may get, as a Tailwind class. */
  width?: string;
}

/** A window over the page. It scrolls if it is taller than the screen, so that its buttons can always be reached. */
export function Dialog({ title, children, width = "max-w-lg" }: DialogProps) {
  return (
    <Overlay className="items-center justify-center bg-ink-950/60 px-4">
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={`max-h-[calc(100dvh-2rem)] w-full ${width} overflow-y-auto rounded-2xl border border-slate-200 bg-white p-6 shadow-2xl font-['Inter']`}
      >
        <h3 className="mb-4 text-sm font-semibold text-slate-900">{title}</h3>
        {children}
      </div>
    </Overlay>
  );
}
