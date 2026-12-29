import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { Node } from "@xyflow/react";
import { NodeConfigPanel } from "./NodeConfigPanel";
import { BoardPriority, BoardStatus, type BoardDto, type EmployeeLiteDto } from "../../types/board";
import { WorkflowNodeType } from "../../types/workflow";

function buildNode(type: string, data: Record<string, unknown>): Node {
  return { id: "n1", type, position: { x: 0, y: 0 }, data };
}

const employees: EmployeeLiteDto[] = [
  { id: "emp-1", fullName: "Sam Miner", jobTitle: "Driller", siteName: "Head Office" },
  { id: "emp-2", fullName: "Pat Driller", jobTitle: "Blaster", siteName: "Head Office" },
];

const boards: BoardDto[] = [
  {
    id: "board-1",
    name: "Shaft 2",
    description: null,
    ownerEmployeeId: "emp-1",
    ownerEmployeeName: "Sam Miner",
    siteId: null,
    siteName: null,
    spaceId: null,
    spaceName: null,
    folderId: null,
    folderName: null,
    isArchived: false,
    priority: BoardPriority.Normal,
    status: BoardStatus.InProgress,
    deadline: null,
    completionPercentage: 0,
    createdAtUtc: "2026-12-01T08:00:00Z",
    members: [{ employeeId: "emp-1", employeeName: "Sam Miner", jobTitle: "Driller", addedAtUtc: "2026-12-01T08:00:00Z" }],
  },
];

function renderPanel(node: Node | null, onChange = vi.fn()) {
  render(<NodeConfigPanel node={node} boards={boards} employees={employees} onChange={onChange} onClose={vi.fn()} />);
  return onChange;
}

describe("NodeConfigPanel", () => {
  it("shows a placeholder when no node is selected", () => {
    renderPanel(null);
    expect(screen.getByText("Select a node to configure it.")).toBeInTheDocument();
  });

  it("calls onChange with the updated message, preserving other fields", () => {
    const onChange = renderPanel(
      buildNode(WorkflowNodeType.Notification, { recipientEmployeeId: "emp-1", message: "old" }),
    );

    fireEvent.change(screen.getByLabelText("Message"), { target: { value: "new message" } });

    expect(onChange).toHaveBeenCalledWith("n1", { recipientEmployeeId: "emp-1", message: "new message" });
  });

  it("lets people choose who gets a notification by name", () => {
    const onChange = renderPanel(buildNode(WorkflowNodeType.Notification, { recipientEmployeeId: "emp-1", message: "" }));
    expect(screen.getByLabelText("Recipient")).toHaveDisplayValue("Sam Miner — Driller");

    fireEvent.change(screen.getByLabelText("Recipient"), { target: { value: "emp-2" } });

    expect(onChange).toHaveBeenCalledWith("n1", { recipientEmployeeId: "emp-2", message: "" });
  });

  it("only offers the members of the board for its tasks", () => {
    const task = { boardId: "board-1", title: "Check the pumps", assigneeEmployeeId: "" };
    renderPanel(buildNode(WorkflowNodeType.BoardTask, task));

    const people = within(screen.getByLabelText("Assign to (optional)")).getAllByRole("option");
    expect(people.map((option) => option.textContent)).toEqual(["Unassigned", "Sam Miner"]);
  });

  it("shows that a board isn't there any more instead of silently using another one", () => {
    renderPanel(buildNode(WorkflowNodeType.AiAgent, { boardId: "gone", instruction: "" }));

    expect(screen.getByLabelText("Board")).toHaveDisplayValue("No longer available (gone)");
  });

  it("renders webhook-specific fields for a webhook node", () => {
    renderPanel(buildNode(WorkflowNodeType.Webhook, { url: "https://example.com", payloadTemplate: "{}" }));

    expect(screen.getByLabelText("Target URL")).toHaveValue("https://example.com");
    expect(screen.getByLabelText("Payload (JSON)")).toHaveValue("{}");
  });

  it("renders condition-specific fields for a condition node", () => {
    renderPanel(buildNode(WorkflowNodeType.Condition, { field: "trigger.x", operator: "equals", value: "1" }));

    expect(screen.getByLabelText("Field (dotted path)")).toHaveValue("trigger.x");
    expect(screen.getByLabelText("Value")).toHaveValue("1");
  });

  it("renders ai agent-specific fields for an aiAgent node", () => {
    renderPanel(buildNode(WorkflowNodeType.AiAgent, { boardId: "board-1", instruction: "Create a task" }));

    expect(screen.getByLabelText("Board")).toHaveDisplayValue("Shaft 2");
    expect(screen.getByLabelText("Instruction")).toHaveValue("Create a task");
  });

  it("renders the script editor for a code node", () => {
    renderPanel(buildNode(WorkflowNodeType.Code, { codeTs: "return 1;", code: "return 1;" }));

    expect(screen.getByText("Script")).toBeInTheDocument();
    expect(screen.getByRole("textbox")).toHaveTextContent("return 1;");
  });
});
