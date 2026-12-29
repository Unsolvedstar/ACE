import { act, fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../../api/client";
import { BoardTaskStatus, type BoardTaskDto } from "../../types/board";
import { TaskFormDialog } from "./TaskFormDialog";

const members = [
  { employeeId: "sam", employeeName: "Sam Miner", jobTitle: "Driller", addedAtUtc: "2026-12-01T08:00:00Z" },
  { employeeId: "pat", employeeName: "Pat Driller", jobTitle: "Driller", addedAtUtc: "2026-12-01T08:00:00Z" },
];

function renderDialog(task?: BoardTaskDto) {
  const props = { boardId: "shaft", members, task, isSubmitting: false, error: null, onClose: () => {} };
  render(<TaskFormDialog {...props} onSubmit={() => {}} />);
}

describe("TaskFormDialog", () => {
  afterEach(() => vi.restoreAllMocks());

  it("doesn't let a suggestion change what was chosen while it was on its way", async () => {
    let answer = (_: unknown) => {};
    vi.spyOn(apiClient, "post").mockReturnValue(new Promise((resolve) => (answer = resolve)));
    renderDialog();
    await userEvent.type(screen.getByLabelText("Title"), "Check the pumps");
    await userEvent.click(screen.getByRole("button", { name: "Suggest" }));
    await userEvent.selectOptions(screen.getByLabelText("Assign to"), "Pat Driller");

    await act(async () =>
      answer({ data: { suggestedAssigneeEmployeeId: "sam", suggestedDueDate: "2027-01-08" } }),
    );

    expect(screen.getByLabelText("Assign to")).toHaveDisplayValue("Pat Driller");
    expect(screen.getByLabelText(/^Due date/)).toHaveValue("2027-01-08");
  });

  it("keeps the person a task is assigned to, also if they have left the board", () => {
    renderDialog({
      id: "task-1",
      boardId: "shaft",
      title: "Check the pumps",
      description: null,
      assigneeEmployeeId: "gone",
      assigneeEmployeeName: "Lee Former",
      createdByEmployeeId: "sam",
      createdByEmployeeName: "Sam Miner",
      status: BoardTaskStatus.Todo,
      dueDate: null,
      createdAtUtc: "2026-12-01T08:00:00Z",
      completedAtUtc: null,
    });

    fireEvent.change(screen.getByLabelText("Title"), { target: { value: "Check both pumps" } });

    expect(screen.getByLabelText("Assign to")).toHaveDisplayValue("Lee Former (no longer on this board)");
  });
});
