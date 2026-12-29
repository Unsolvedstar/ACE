import { useCallback, useEffect, useMemo, useState } from "react";
import { useParams, Link } from "react-router-dom";
import { ArrowLeft, Save } from "lucide-react";
import { ReactFlowProvider, addEdge, useEdgesState, useNodesState, type Connection, type Edge, type Node } from "@xyflow/react";
import { getMyBoards } from "../api/boards";
import { getEmployeeDirectoryLite } from "../api/employees";
import { getWorkflowById, updateWorkflow } from "../api/workflows";
import { getWorkflowRunById, getWorkflowRunHistory, triggerWorkflowRun } from "../api/workflowRuns";
import { extractErrorMessage } from "../api/client";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { useToast } from "../components/ToastProvider";
import { uniqueId } from "../lib/uniqueId";
import { useLoad } from "../lib/useLoad";
import { useWorkflowRunHub } from "../lib/useWorkflowRunHub";
import { WorkflowCanvas } from "../components/workflows/WorkflowCanvas";
import { NodePalette } from "../components/workflows/NodePalette";
import { NodeConfigPanel } from "../components/workflows/NodeConfigPanel";
import { RunStatusOverlay } from "../components/workflows/RunStatusOverlay";
import { RunHistoryList } from "../components/workflows/RunHistoryList";
import type { BoardDto, EmployeeLiteDto } from "../types/board";
import {
  ConditionOperator,
  WorkflowNodeType,
  WorkflowRunStatus,
  type WorkflowGraph,
  type WorkflowRunDto,
} from "../types/workflow";

function defaultDataFor(nodeType: WorkflowNodeType): Record<string, unknown> {
  switch (nodeType) {
    case WorkflowNodeType.Notification:
      return { label: "Send Notification", recipientEmployeeId: "", message: "" };
    case WorkflowNodeType.Webhook:
      return { label: "Call Webhook", url: "", payloadTemplate: "{}" };
    case WorkflowNodeType.BoardTask:
      return { label: "Create Board Task", boardId: "", title: "" };
    case WorkflowNodeType.Condition:
      return { label: "Condition", field: "", operator: ConditionOperator.Equals, value: "" };
    case WorkflowNodeType.Code:
      return { label: "Code", codeTs: "", code: "" };
    case WorkflowNodeType.AiAgent:
      return { label: "AI Agent", boardId: "", instruction: "" };
    default:
      return { label: "Manual Trigger" };
  }
}

function toGraphJson(nodes: Node[], edges: Edge[]): string {
  const graph: WorkflowGraph = {
    nodes: nodes.map((n) => ({ id: n.id, type: n.type as WorkflowNodeType, position: n.position, data: n.data })),
    edges: edges.map((e) => ({ id: e.id, source: e.source, target: e.target, sourceHandle: e.sourceHandle ?? null })),
  };
  return JSON.stringify(graph);
}

export function WorkflowEditorPage() {
  const { workflowId } = useParams<{ workflowId: string }>();
  // The key makes another workflow start afresh, so that this one can't be saved over it.
  return workflowId ? <WorkflowEditor key={workflowId} workflowId={workflowId} /> : null;
}

function WorkflowEditor({ workflowId }: { workflowId: string }) {
  const { showSuccess, showError } = useToast();

  const [name, setName] = useState("");
  const [description, setDescription] = useState<string | undefined>(undefined);
  const [saved, setSaved] = useState({ name: "", graphJson: "" });
  const [isSaving, setIsSaving] = useState(false);
  const [isTriggering, setIsTriggering] = useState(false);

  const [nodes, setNodes, onNodesChange] = useNodesState<Node>([]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([]);
  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [boards, setBoards] = useState<BoardDto[]>([]);
  const [employees, setEmployees] = useState<EmployeeLiteDto[]>([]);

  const [runs, setRuns] = useState<WorkflowRunDto[]>([]);
  const [activeRunId, setActiveRunId] = useState<string | null>(null);
  const [refreshError, setRefreshError] = useState<string | null>(null);
  const activeRun = useMemo(() => runs.find((r) => r.id === activeRunId) ?? null, [runs, activeRunId]);

  const load = useCallback(async () => {
    const [workflow, history, myBoards, everyone] = await Promise.all([
      getWorkflowById(workflowId),
      getWorkflowRunHistory(workflowId),
      getMyBoards(),
      getEmployeeDirectoryLite(),
    ]);
    const graph = JSON.parse(workflow.graphJson) as WorkflowGraph;
    const loadedNodes = graph.nodes.map((n) => ({ id: n.id, type: n.type, position: n.position, data: n.data }));
    const loadedEdges = graph.edges.map((e) => ({
      id: e.id,
      source: e.source,
      target: e.target,
      sourceHandle: e.sourceHandle ?? undefined,
    }));
    setName(workflow.name);
    setDescription(workflow.description ?? undefined);
    setNodes(loadedNodes);
    setEdges(loadedEdges);
    setSaved({ name: workflow.name, graphJson: toGraphJson(loadedNodes, loadedEdges) });
    setRuns(history);
    setActiveRunId(history[0]?.id ?? null);
    setBoards(myBoards);
    setEmployees(everyone);
  }, [workflowId, setNodes, setEdges]);
  const page = useLoad(load);

  const refreshActiveRun = useCallback(async () => {
    if (!activeRunId) return;
    try {
      const run = await getWorkflowRunById(workflowId, activeRunId);
      setRuns((prev) => {
        const others = prev.filter((r) => r.id !== run.id);
        return [run, ...others].sort((a, b) => (a.queuedAtUtc < b.queuedAtUtc ? 1 : -1));
      });
      setRefreshError(null);
    } catch (err) {
      setRefreshError(extractErrorMessage(err));
    }
  }, [workflowId, activeRunId]);

  useWorkflowRunHub(activeRunId ?? undefined, refreshActiveRun);

  // Fallback poll while a run is in flight: this workflow engine can finish a run in well under
  // a second, so the browser's SignalR connection frequently loses the race and joins the run's
  // group only after every event has already fired, leaving the UI stuck showing "Queued" with
  // nothing left to notify it. SignalR is a convenience layer, not the source of truth (same
  // philosophy as useBoardHub) - poll until the run reaches a terminal status.
  useEffect(() => {
    if (!activeRun || (activeRun.status !== WorkflowRunStatus.Queued && activeRun.status !== WorkflowRunStatus.Running)) {
      return;
    }
    const interval = setInterval(refreshActiveRun, 1000);
    return () => clearInterval(interval);
  }, [activeRun, refreshActiveRun]);

  // The canvas shows how far the active run is. That isn't part of the workflow itself.
  const nodesWithStatus = useMemo(
    () =>
      nodes.map((node) => ({
        ...node,
        data: { ...node.data, status: activeRun?.steps.find((s) => s.nodeId === node.id)?.status },
      })),
    [nodes, activeRun],
  );

  const handleAddNode = useCallback(
    (nodeType: WorkflowNodeType, position: { x: number; y: number }) => {
      setNodes((prev) => [...prev, { id: uniqueId(), type: nodeType, position, data: defaultDataFor(nodeType) }]);
    },
    [setNodes],
  );

  const handleConnect = useCallback(
    (connection: Connection) => setEdges((prev) => addEdge(connection, prev)),
    [setEdges],
  );

  const handleNodeDataChange = useCallback(
    (nodeId: string, data: Record<string, unknown>) => {
      setNodes((prev) => prev.map((node) => (node.id === nodeId ? { ...node, data } : node)));
    },
    [setNodes],
  );

  const selectedNode = nodes.find((n) => n.id === selectedNodeId) ?? null;
  const graphJson = toGraphJson(nodes, edges);
  const hasUnsavedChanges = name !== saved.name || graphJson !== saved.graphJson;

  /** False if it couldn't be saved. */
  async function save(): Promise<boolean> {
    setIsSaving(true);
    try {
      await updateWorkflow(workflowId, { name, description, graphJson });
      setSaved({ name, graphJson });
      return true;
    } catch (err) {
      showError(extractErrorMessage(err));
      return false;
    } finally {
      setIsSaving(false);
    }
  }

  async function handleSave() {
    if (await save()) showSuccess("The workflow was saved.");
  }

  async function handleRun() {
    setIsTriggering(true);
    try {
      // The server runs what was saved, and people expect it to run what they see.
      if (hasUnsavedChanges && !(await save())) return;
      const run = await triggerWorkflowRun(workflowId);
      setRuns((prev) => [run, ...prev]);
      setActiveRunId(run.id);
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setIsTriggering(false);
    }
  }

  const backLink = (
    <Link to="/workflows" aria-label="Back to workflows" className="text-slate-500 transition-colors hover:text-slate-700">
      <ArrowLeft className="h-4 w-4" />
    </Link>
  );

  // Without the workflow there is nothing to edit, and an empty one must not be saved over it.
  if (page.status !== "loaded") {
    return (
      <LoadStatus state={page} className="flex flex-col gap-4">
        {backLink}
        {page.isLoading && <EmptyNote className="text-sm text-slate-500">Loading...</EmptyNote>}
      </LoadStatus>
    );
  }

  return (
    <div className="flex h-[calc(100vh-8rem)] flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex min-w-0 grow basis-64 items-center gap-3">
          {backLink}
          <input
            aria-label="Workflow name"
            value={name}
            onChange={(e) => setName(e.target.value)}
            className="min-w-0 flex-1 border-none bg-transparent text-lg font-semibold text-slate-900 focus:outline-none"
          />
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <RunStatusOverlay
            status={activeRun ? activeRun.status : null}
            errorMessage={refreshError ?? activeRun?.errorMessage}
            isTriggering={isTriggering}
            runLabel={hasUnsavedChanges ? "Save and run" : "Run now"}
            onRun={handleRun}
          />
          {hasUnsavedChanges && <span className="text-xs text-amber-700">Unsaved changes</span>}
          <button
            type="button"
            onClick={handleSave}
            disabled={isSaving}
            className="flex items-center gap-1.5 rounded-lg border border-slate-300 px-3 py-2 text-xs font-semibold text-slate-700 transition-colors hover:bg-slate-100 disabled:opacity-50"
          >
            <Save className="h-3.5 w-3.5" />
            {isSaving ? "Saving..." : "Save"}
          </button>
        </div>
      </div>

      <div className="flex min-h-0 flex-1 gap-3 overflow-x-auto">
        <NodePalette onAdd={(type) => handleAddNode(type, { x: 80 + nodes.length * 40, y: 80 + nodes.length * 40 })} />

        <div className="min-w-80 flex-1">
          <ReactFlowProvider>
            <WorkflowCanvas
              nodes={nodesWithStatus}
              edges={edges}
              onNodesChange={onNodesChange}
              onEdgesChange={onEdgesChange}
              onConnect={handleConnect}
              onAddNode={handleAddNode}
              onNodeClick={setSelectedNodeId}
              onPaneClick={() => setSelectedNodeId(null)}
            />
          </ReactFlowProvider>
        </div>

        <div className="flex w-72 shrink-0 flex-col gap-3">
          <NodeConfigPanel
            key={selectedNodeId}
            node={selectedNode}
            boards={boards}
            employees={employees}
            onChange={handleNodeDataChange}
            onClose={() => setSelectedNodeId(null)}
          />
          <div className="flex flex-col gap-2 overflow-y-auto rounded-xl border border-slate-200 bg-slate-100 p-3">
            <p className="px-1 text-[10px] font-semibold uppercase tracking-wide text-slate-500">Run history</p>
            <RunHistoryList runs={runs} activeRunId={activeRunId} onSelect={setActiveRunId} />
          </div>
        </div>
      </div>
    </div>
  );
}
