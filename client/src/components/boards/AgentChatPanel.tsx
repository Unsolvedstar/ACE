import { useCallback, useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Send, Sparkles, X } from "lucide-react";
import { approveAgentAction, getAgentActions, rejectAgentAction } from "../../api/agentActions";
import { getAgentMessages, getOrCreateConversation, sendAgentMessage } from "../../api/agents";
import { extractErrorMessage } from "../../api/client";
import { useLoad } from "../../lib/useLoad";
import { AgentActionStatus, AgentMessageRole, type AgentActionAuditDto, type AgentMessageDto } from "../../types/agent";
import { Overlay } from "../Dialog";
import { EmptyNote, LoadStatus } from "../LoadStatus";
import { AgentActionCard } from "./AgentActionCard";

const QUICK_PROMPTS = ["What's overdue?", "Show workload", "Standup summary"];

function ChatBubble({ role, children }: { role: AgentMessageRole; children: ReactNode }) {
  const isUser = role === AgentMessageRole.User;
  return (
    <div className={`flex ${isUser ? "justify-end" : "justify-start"}`}>
      <div
        className={`max-w-[85%] whitespace-pre-wrap break-words rounded-xl px-3 py-2 text-sm ${
          isUser ? "border border-gold-500/40 bg-gold-500/10 text-slate-900" : "bg-slate-50 text-slate-800"
        }`}
      >
        {children}
      </div>
    </div>
  );
}

interface AgentChatPanelProps {
  boardId: string;
  canDecideActions: boolean;
  refreshSignal?: number;
  onClose: () => void;
}

export function AgentChatPanel({ boardId, canDecideActions, refreshSignal, onClose }: AgentChatPanelProps) {
  const [messages, setMessages] = useState<AgentMessageDto[]>([]);
  // What the assistant suggested with an answer, by the id of that answer.
  const [turnActions, setTurnActions] = useState<Record<string, AgentActionAuditDto[]>>({});
  const [pendingActions, setPendingActions] = useState<AgentActionAuditDto[]>([]);
  const [draft, setDraft] = useState("");
  // What the assistant is thinking about, which can take minutes.
  const [question, setQuestion] = useState<string | null>(null);
  const [busyActionId, setBusyActionId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const messagesEndRef = useRef<HTMLDivElement | null>(null);

  const load = useCallback(async () => {
    const [, existingMessages, pending] = await Promise.all([
      getOrCreateConversation(boardId),
      getAgentMessages(boardId),
      getAgentActions(boardId, AgentActionStatus.Proposed),
    ]);
    setMessages(existingMessages);
    setPendingActions(pending);
  }, [boardId]);
  const chat = useLoad(load);

  // All of them, because someone else may have decided about one that is still in the chat here.
  const refreshActions = useCallback(async () => {
    try {
      const actions = await getAgentActions(boardId);
      setPendingActions(actions.filter((a) => a.status === AgentActionStatus.Proposed));
      setTurnActions((prev) =>
        Object.fromEntries(
          Object.entries(prev).map(([messageId, shown]) => [
            messageId,
            shown.map((a) => actions.find((latest) => latest.id === a.id) ?? a),
          ]),
        ),
      );
    } catch (err) {
      setError(extractErrorMessage(err));
    }
  }, [boardId]);

  useEffect(() => {
    if (refreshSignal) void refreshActions();
  }, [refreshSignal, refreshActions]);

  useEffect(() => {
    messagesEndRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [messages, question]);

  /** False if there was no answer. */
  async function ask(content: string): Promise<boolean> {
    setQuestion(content);
    setError(null);
    try {
      const result = await sendAgentMessage(boardId, { content });
      setMessages((prev) => [...prev, result.userMessage, result.assistantMessage]);
      if (result.proposedActions.length > 0) {
        setTurnActions((prev) => ({ ...prev, [result.assistantMessage.id]: result.proposedActions }));
      }
      return true;
    } catch (err) {
      setError(extractErrorMessage(err));
      return false;
    } finally {
      setQuestion(null);
    }
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (question !== null || !draft.trim()) return;
    setDraft("");
    if (!(await ask(draft))) setDraft((prev) => prev || draft);
  }

  function applyActionUpdate(updated: AgentActionAuditDto) {
    setPendingActions((prev) => prev.filter((a) => a.id !== updated.id));
    setTurnActions((prev) => {
      const next = { ...prev };
      for (const key of Object.keys(next)) {
        next[key] = next[key].map((a) => (a.id === updated.id ? updated : a));
      }
      return next;
    });
  }

  async function decide(actionId: string, decision: () => Promise<AgentActionAuditDto>) {
    setBusyActionId(actionId);
    setError(null);
    try {
      applyActionUpdate(await decision());
    } catch (err) {
      setError(extractErrorMessage(err));
      // Someone else may have been faster.
      await refreshActions();
    } finally {
      setBusyActionId(null);
    }
  }

  const renderAction = (action: AgentActionAuditDto) => (
    <AgentActionCard
      key={action.id}
      action={action}
      canDecide={canDecideActions}
      onApprove={(id) => void decide(id, () => approveAgentAction(boardId, id))}
      onReject={(id, reason) => void decide(id, () => rejectAgentAction(boardId, id, { reason }))}
      isBusy={busyActionId === action.id}
    />
  );

  const shownInChat = new Set(Object.values(turnActions).flatMap((actions) => actions.map((a) => a.id)));
  const otherPendingActions = pendingActions.filter((a) => !shownInChat.has(a.id));

  return (
    <Overlay className="justify-end bg-ink-950/60">
      <div className="flex h-full w-full max-w-md flex-col border-l border-slate-200 bg-white shadow-2xl font-['Inter']">
        <div className="flex items-center justify-between border-b border-slate-200 px-4 py-3">
          <div className="flex items-center gap-2">
            <Sparkles className="h-4 w-4 text-gold-700" />
            <h3 className="text-sm font-semibold text-slate-900">AI Assistant</h3>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Close"
            className="rounded-md p-1 text-slate-500 transition-colors hover:bg-slate-100 hover:text-slate-600"
          >
            <X className="h-4 w-4" />
          </button>
        </div>

        {otherPendingActions.length > 0 && (
          <div className="flex max-h-[40%] shrink-0 flex-col gap-2 overflow-y-auto border-b border-slate-200 px-4 py-3">
            <span className="text-[10px] font-semibold uppercase tracking-wide text-slate-500">
              Pending actions ({otherPendingActions.length})
            </span>
            {otherPendingActions.map(renderAction)}
          </div>
        )}

        <LoadStatus state={chat} className="flex flex-1 flex-col gap-2 overflow-y-auto px-4 py-3">
          {messages.length === 0 && question === null && (
            <EmptyNote className="text-sm text-slate-500">
              Ask me about this board — what's overdue, who's busy, get a standup summary, or ask me to create or
              update a task.
            </EmptyNote>
          )}
          {messages.map((message) => (
            <div key={message.id} className="flex flex-col gap-2">
              <ChatBubble role={message.role}>{message.content}</ChatBubble>
              {turnActions[message.id]?.map(renderAction)}
            </div>
          ))}
          {question !== null && (
            <>
              <ChatBubble role={AgentMessageRole.User}>{question}</ChatBubble>
              <p role="status" className="animate-pulse text-sm text-slate-500">
                Thinking...
              </p>
            </>
          )}
          <div ref={messagesEndRef} />
        </LoadStatus>

        <div className="flex flex-wrap gap-1.5 border-t border-slate-200 px-4 pt-2">
          {QUICK_PROMPTS.map((prompt) => (
            <button
              key={prompt}
              type="button"
              disabled={question !== null}
              onClick={() => void ask(prompt)}
              className="rounded-full border border-slate-300 px-2.5 py-1 text-[11px] font-medium text-slate-600 transition-colors hover:bg-slate-50 disabled:opacity-50"
            >
              {prompt}
            </button>
          ))}
        </div>

        {error && <p className="px-4 pt-2 text-sm text-red-600">{error}</p>}

        <form onSubmit={handleSubmit} className="flex items-center gap-2 px-4 py-3">
          <input
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder="Ask the assistant..."
            className="flex-1 rounded-lg border border-slate-200 bg-slate-50 px-3 py-2 text-sm text-slate-900 placeholder:text-slate-400 focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
          />
          <button
            type="submit"
            disabled={question !== null || !draft.trim()}
            aria-label="Send"
            className="rounded-lg bg-gold-600 p-2 text-white transition-colors hover:bg-gold-500 disabled:opacity-50"
          >
            <Send className="h-4 w-4" />
          </button>
        </form>
      </div>
    </Overlay>
  );
}
