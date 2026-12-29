import { act, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../../api/client";
import { noConnection, openPage } from "../../test/pages";
import { AgentActionStatus, AgentMessageRole, AgentToolName } from "../../types/agent";
import { EmployeeRole } from "../../types/auth";
import { AgentChatPanel } from "./AgentChatPanel";

const suggestion = {
  id: "action-1",
  toolName: AgentToolName.CreateTask,
  summary: 'Create the task "Check the pumps"',
  status: AgentActionStatus.Proposed,
};

describe("AgentChatPanel", () => {
  let answer: { resolve: (data: unknown) => void; reject: (error: Error) => void };

  beforeEach(async () => {
    vi.spyOn(apiClient, "post").mockReturnValue(
      new Promise((resolve, reject) => (answer = { resolve: (data) => resolve({ data }), reject })),
    );
    const panel = <AgentChatPanel boardId="shaft" canDecideActions onClose={() => {}} />;
    openPage(panel, EmployeeRole.Employee, { "/boards/shaft/agent/actions": [suggestion] });
    await userEvent.type(screen.getByPlaceholderText("Ask the assistant..."), "Check the pumps please");
    await userEvent.click(screen.getByRole("button", { name: "Send" }));
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it("shows the question while the assistant is thinking about it", async () => {
    expect(screen.getByText("Check the pumps please")).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Thinking...");

    const message = (id: string, role: AgentMessageRole, content: string) => ({ id, role, content, createdAtUtc: "" });
    await act(async () =>
      answer.resolve({
        userMessage: message("1", AgentMessageRole.User, "Check the pumps please"),
        assistantMessage: message("2", AgentMessageRole.Assistant, "I suggest this:"),
        proposedActions: [suggestion],
      }),
    );

    expect(screen.queryByText("Thinking...")).not.toBeInTheDocument();
    expect(screen.getByText("I suggest this:")).toBeInTheDocument();
    // It is also among the pending ones, but once is enough.
    expect(screen.getAllByText(suggestion.summary)).toHaveLength(1);
  });

  it("gives the question back if there was no answer", async () => {
    await act(async () => answer.reject(noConnection()));

    expect(screen.getByPlaceholderText("Ask the assistant...")).toHaveValue("Check the pumps please");
    expect(screen.getByText(/The server can't be reached\./)).toBeInTheDocument();
  });
});
