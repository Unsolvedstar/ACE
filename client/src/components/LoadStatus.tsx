import { createContext, useContext, type ReactNode } from "react";
import type { LoadState } from "../lib/useLoad";

const StatusContext = createContext<LoadState["status"]>("loaded");

interface LoadStatusProps {
  state: LoadState;
  children: ReactNode;
  className?: string;
}

/** Goes around whatever a page loads. Says so if that didn't work, and lets every EmptyNote inside know whether its
 * list is really empty. */
export function LoadStatus({ state, children, className }: LoadStatusProps) {
  return (
    <StatusContext.Provider value={state.status}>
      <div className={className}>
        {state.error && <LoadError state={state} />}
        {children}
      </div>
    </StatusContext.Provider>
  );
}

export function LoadError({ state }: { state: LoadState }) {
  return (
    <div
      role="alert"
      className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
    >
      <span>{state.error}</span>
      <button
        type="button"
        onClick={() => void state.reload()}
        className="rounded-md border border-red-300 px-3 py-1 text-xs font-medium hover:bg-red-100"
      >
        Try again
      </button>
    </div>
  );
}

/** For something small that couldn't be loaded, such as the files of one item in a list. */
export function RetryNote({ children, onRetry }: { children: ReactNode; onRetry: () => Promise<void> }) {
  return (
    <p className="text-xs text-red-600">
      {children}{" "}
      <button type="button" onClick={() => void onRetry()} className="font-medium underline">
        Try again
      </button>
    </p>
  );
}

interface EmptyNoteProps {
  children: ReactNode;
  className?: string;
}

/** What a list shows while there is nothing in it. */
export function EmptyNote({ children, className = "px-6 py-8 text-center text-sm text-slate-500" }: EmptyNoteProps) {
  const status = useContext(StatusContext);
  return (
    <p className={className}>
      {status === "loaded" ? children : status === "loading" ? "Loading..." : "This couldn't be loaded."}
    </p>
  );
}
