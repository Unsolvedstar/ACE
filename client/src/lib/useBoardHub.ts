import { useEffect, useRef } from "react";
import { joinHubGroup } from "./hubGroup";

/** Joins the given board's SignalR group and calls onBoardUpdated whenever the server
 * broadcasts a change (task created/updated/status changed/deleted) — used to silently
 * refetch instead of tracking a live document diff. onAgentActivityUpdated fires when the
 * AI assistant proposes, executes, or has one of its actions approved/rejected. Both are
 * also called when a lost connection is back, because there may have been changes meanwhile. */
export function useBoardHub(
  boardId: string | undefined,
  onBoardUpdated: () => void,
  onAgentActivityUpdated?: () => void,
) {
  const callbackRef = useRef(onBoardUpdated);
  callbackRef.current = onBoardUpdated;
  const agentCallbackRef = useRef(onAgentActivityUpdated);
  agentCallbackRef.current = onAgentActivityUpdated;

  useEffect(() => {
    if (!boardId) return;
    return joinHubGroup("/hubs/board", "JoinBoard", boardId, {
      BoardUpdated: () => callbackRef.current(),
      AgentActivityUpdated: () => agentCallbackRef.current?.(),
    });
  }, [boardId]);
}
