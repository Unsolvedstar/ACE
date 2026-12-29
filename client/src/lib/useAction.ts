import { useCallback, useState } from "react";
import { extractErrorMessage } from "../api/client";
import { useToast } from "../components/ToastProvider";

/** For what someone does with something in a list, such as approving it. Shows why if that didn't work, wherever on
 * the page they are. The list is loaded again either way: someone else may have dealt with it already. */
export function useAction(reload: () => Promise<void>) {
  const { showError } = useToast();
  const [isBusy, setIsBusy] = useState(false);

  const act = useCallback(
    async (action: () => Promise<unknown>): Promise<boolean> => {
      setIsBusy(true);
      try {
        await action();
        return true;
      } catch (err) {
        showError(extractErrorMessage(err));
        return false;
      } finally {
        await reload();
        setIsBusy(false);
      }
    },
    [reload, showError],
  );

  return { isBusy, act };
}
