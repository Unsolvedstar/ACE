import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { Node } from "@xyflow/react";
import { Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { noConnection, openPage } from "../test/pages";
import { EmployeeRole } from "../types/auth";
import { WorkflowNodeType, WorkflowRunStatus } from "../types/workflow";
import { WorkflowEditorPage } from "./WorkflowEditorPage";

vi.mock("../lib/useWorkflowRunHub", () => ({ useWorkflowRunHub: () => {} }));
// Needs a real browser to draw anything.
vi.mock("../components/workflows/WorkflowCanvas", () => ({
  WorkflowCanvas: ({ nodes }: { nodes: Node[] }) => <p>{nodes.length} nodes</p>,
}));

const graph = {
  nodes: [{ id: "start", type: WorkflowNodeType.ManualTrigger, position: { x: 0, y: 0 }, data: { label: "Start" } }],
  edges: [],
};
const workflow = { id: "report", name: "Monthly report", description: null, graphJson: JSON.stringify(graph) };

function openEditor(answer: unknown) {
  const page = (
    <Routes>
      <Route path="/workflows/:workflowId" element={<WorkflowEditorPage />} />
    </Routes>
  );
  openPage(page, EmployeeRole.HR, { "/workflows/report": answer }, "/workflows/report");
}

const press = (name: string) => userEvent.click(screen.getByRole("button", { name }));

describe("WorkflowEditorPage", () => {
  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it("has nothing to save if the workflow couldn't be loaded, because that would empty it", async () => {
    openEditor(noConnection());

    expect(await screen.findByRole("alert")).toHaveTextContent("The server can't be reached.");
    expect(screen.queryByRole("button", { name: "Save" })).not.toBeInTheDocument();
  });

  it("saves what is on the screen before it runs it", async () => {
    const calls: string[] = [];
    const patch = vi.spyOn(apiClient, "patch").mockImplementation(async () => {
      calls.push("save");
      return { data: workflow };
    });
    vi.spyOn(apiClient, "post").mockImplementation(async () => {
      calls.push("run");
      return { data: { id: "run-1", status: WorkflowRunStatus.Succeeded, queuedAtUtc: "2026-12-01T08:00:00Z", steps: [] } };
    });
    openEditor(workflow);
    expect(await screen.findByText("1 nodes")).toBeInTheDocument();
    expect(screen.queryByText("Unsaved changes")).not.toBeInTheDocument();

    await press("Send Notification");
    expect(screen.getByText("2 nodes")).toBeInTheDocument();
    expect(screen.getByText("Unsaved changes")).toBeInTheDocument();
    await press("Save and run");

    await vi.waitFor(() => expect(calls).toEqual(["save", "run"]));
    const { graphJson } = patch.mock.calls[0][1] as { graphJson: string };
    expect(JSON.parse(graphJson).nodes).toHaveLength(2);
    expect(await screen.findByRole("button", { name: "Run now" })).toBeInTheDocument();
  });

  it("doesn't run an older version if the changes couldn't be saved", async () => {
    vi.spyOn(apiClient, "patch").mockRejectedValue(noConnection());
    const post = vi.spyOn(apiClient, "post").mockResolvedValue({ data: {} });
    openEditor(workflow);
    await screen.findByText("1 nodes");

    await press("Send Notification");
    await press("Save and run");

    expect(await screen.findByRole("alert")).toHaveTextContent("The server can't be reached.");
    expect(post).not.toHaveBeenCalled();
  });
});
