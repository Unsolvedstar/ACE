import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Link, Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { noConnection, openPage } from "../test/pages";
import { EmployeeRole } from "../types/auth";
import { BoardPriority, BoardStatus, BoardTaskStatus, type BoardDto } from "../types/board";
import { BoardDetailPage } from "./BoardDetailPage";

vi.mock("../lib/useBoardHub", () => ({ useBoardHub: () => {} }));

const member = (employeeId: string, employeeName: string) => ({
  employeeId,
  employeeName,
  jobTitle: "Driller",
  addedAtUtc: "2026-12-01T08:00:00Z",
});

const board: BoardDto = {
  id: "shaft",
  name: "Shaft 2",
  description: null,
  ownerEmployeeId: "me",
  ownerEmployeeName: "Me Myself",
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
  members: [member("me", "Me Myself")],
};

function openBoard(answers: Record<string, unknown> = {}) {
  openPage(
    <>
      <Link to="/kpi/boards/pumps">Another board</Link>
      <Routes>
        <Route path="/kpi/boards/:boardId" element={<BoardDetailPage />} />
      </Routes>
    </>,
    EmployeeRole.Employee,
    { "/boards/shaft": board, ...answers },
    "/kpi/boards/shaft",
  );
  return screen.findByRole("heading", { name: "Shaft 2" });
}

const press = (name: string | RegExp) => userEvent.click(screen.getByRole("button", { name }));

describe("BoardDetailPage", () => {
  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it("adds a task to the column that its button belongs to", async () => {
    const post = vi.spyOn(apiClient, "post").mockResolvedValue({
      data: { id: "task-1", title: "Check the pumps", status: BoardTaskStatus.InProgress },
    });
    await openBoard();

    await press("Add task to In Progress");
    await userEvent.type(screen.getByLabelText("Title"), "Check the pumps");
    await press("Create task");

    expect(await screen.findByText("Check the pumps")).toBeInTheDocument();
    expect(post).toHaveBeenCalledWith("/boards/shaft/tasks", {
      title: "Check the pumps",
      status: BoardTaskStatus.InProgress,
    });
  });

  it("goes on with the people who are still missing after one couldn't be added", async () => {
    const people = ["Sam Miner", "Pat Driller"].map((fullName, i) => ({ id: `new-${i}`, fullName, jobTitle: "Driller" }));
    const added: string[] = [];
    let isOffline = false;
    vi.spyOn(apiClient, "post").mockImplementation(async (_, body) => {
      const { employeeId } = body as { employeeId: string };
      if (isOffline) throw noConnection();
      added.push(employeeId);
      // The connection is lost after the first one.
      isOffline = added.length === 1;
      const members = [...board.members, ...added.map((id) => member(id, `Employee ${id}`))];
      return { data: { ...board, members } };
    });
    await openBoard({ "/employees/directory-lite": people });
    await press("Add member");
    await userEvent.click(await screen.findByRole("button", { name: /Sam Miner/ }));
    await press(/Pat Driller/);

    await press("Add selected");
    expect(await screen.findByText(/The server can't be reached\./)).toBeInTheDocument();
    isOffline = false;
    await press("Add selected");

    await vi.waitFor(() => expect(added).toEqual(["new-0", "new-1"]));
  });

  it("doesn't change how the assistant is set while that isn't known", async () => {
    const patch = vi.spyOn(apiClient, "patch").mockResolvedValue({ data: board });
    const put = vi.spyOn(apiClient, "put").mockResolvedValue({ data: {} });
    await openBoard({ "/boards/shaft/agent/settings": noConnection() });

    await press("Board settings");
    const dialog = within(screen.getByRole("dialog"));
    expect(await dialog.findByText(/The server can't be reached\./)).toBeInTheDocument();
    expect(dialog.getByRole("checkbox")).toBeDisabled();
    await press("Save");

    expect(await screen.findByText("The board settings were saved.")).toBeInTheDocument();
    expect(patch).toHaveBeenCalledTimes(1);
    expect(put).not.toHaveBeenCalled();
  });

  it("doesn't leave the previous board there if the next one can't be loaded", async () => {
    await openBoard({ "/boards/pumps": noConnection() });

    await userEvent.click(screen.getByText("Another board"));

    expect(await screen.findByRole("alert")).toHaveTextContent("The server can't be reached.");
    expect(screen.queryByText("Shaft 2")).not.toBeInTheDocument();
  });
});
