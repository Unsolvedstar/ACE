import { useCallback, useEffect, useRef, useState } from "react";
import { extractErrorMessage } from "../api/client";

export interface LoadState {
  /** "failed" only if nothing has been loaded yet. After that, what is on the page stays there. */
  status: "loading" | "loaded" | "failed";
  /** Also set if only loading it again failed. */
  error: string | null;
  isLoading: boolean;
  reload: () => Promise<void>;
}

/** Loads what a page needs, now and whenever `load` changes, and keeps track of how that is going.
 *
 * Answers don't always arrive in the order of the questions. A page that asks something else before it has its
 * answer, such as when someone types in a search field, has to check `isCurrent` before it uses one.
 *
 * Something that isn't always visible, such as a menu, can wait until it is: `isNeeded`. */
export function useLoad(load: (isCurrent: () => boolean) => Promise<unknown>, isNeeded = true): LoadState {
  const [state, setState] = useState({ hasLoaded: false, isLoading: true, error: null as string | null });
  const latest = useRef(0);

  const reload = useCallback(async () => {
    latest.current += 1;
    const attempt = latest.current;
    const isCurrent = () => attempt === latest.current;
    setState((prev) => ({ ...prev, isLoading: true, error: null }));
    try {
      await load(isCurrent);
      if (isCurrent()) setState({ hasLoaded: true, isLoading: false, error: null });
    } catch (err) {
      if (isCurrent()) setState((prev) => ({ ...prev, isLoading: false, error: extractErrorMessage(err) }));
    }
  }, [load]);

  useEffect(() => {
    if (!isNeeded) return;
    void reload();
    return () => {
      latest.current += 1;
    };
  }, [reload, isNeeded]);

  const { hasLoaded, isLoading, error } = state;
  return { status: hasLoaded ? "loaded" : isLoading ? "loading" : "failed", error, isLoading, reload };
}
