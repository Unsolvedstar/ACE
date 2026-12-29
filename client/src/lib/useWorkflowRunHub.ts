import { useEffect, useRef } from "react";
import { joinHubGroup } from "./hubGroup";

/** Joins the given workflow run's SignalR group and calls onRunUpdated whenever the server
 * broadcasts a run or step status change, or when a lost connection is back - used to silently
 * refetch/refresh the canvas instead of tracking a live document diff, same convenience-layer
 * philosophy as useBoardHub. */
export function useWorkflowRunHub(runId: string | undefined, onRunUpdated: () => void) {
  const callbackRef = useRef(onRunUpdated);
  callbackRef.current = onRunUpdated;

  useEffect(() => {
    if (!runId) return;
    const handleUpdate = () => callbackRef.current();
    return joinHubGroup("/hubs/workflow", "JoinRun", runId, { RunUpdated: handleUpdate, StepUpdated: handleUpdate });
  }, [runId]);
}
