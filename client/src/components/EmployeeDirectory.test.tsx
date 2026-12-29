import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { downloadCsv } from "../lib/csv";
import { openPage } from "../test/pages";
import { EmployeeRole } from "../types/auth";
import type { EmployeeDirectoryQuery, EmployeeSummaryDto } from "../types/employee";
import { EmployeeDirectory } from "./EmployeeDirectory";

vi.mock("../lib/csv", () => ({ downloadCsv: vi.fn() }));

const employee = (number: number, managerName: string | null = null): EmployeeSummaryDto => ({
  id: `employee-${number}`,
  employeeNumber: `M-${number}`,
  fullName: `Miner ${number}`,
  email: `miner${number}@example.com`,
  jobTitle: "Driller",
  role: EmployeeRole.Employee,
  requestedRole: null,
  siteName: "Head Office",
  isActive: true,
  createdAtUtc: "2026-12-01T08:00:00Z",
  managerId: managerName && "manager",
  managerName,
});

/** Stands in for a server that has this many employees, and gives them out page by page like the real one. */
function openDirectory(count: number, matches: (query: EmployeeDirectoryQuery) => boolean = () => true) {
  const everyone = Array.from({ length: count }, (_, i) => employee(i + 1, i === 0 ? "Naledi HR" : null));
  const questions: EmployeeDirectoryQuery[] = [];
  openPage(<EmployeeDirectory canManage />, EmployeeRole.HR, {
    "/employees": (query: EmployeeDirectoryQuery) => {
      const { page = 1, pageSize = 25 } = query;
      if (query.hasRequestedRole) return { items: [], totalCount: 0 };
      questions.push(query);
      const found = matches(query) ? everyone : [];
      return { items: found.slice((page - 1) * pageSize, page * pageSize), totalCount: found.length };
    },
  });
  return questions;
}

const rowOf = (name: string) => within(screen.getByText(name).closest("tr")!);

describe("EmployeeDirectory", () => {
  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it("exports everyone, also if they are more than the server gives out at once", async () => {
    openDirectory(1500);
    await screen.findByText("Miner 1");

    await userEvent.click(screen.getByRole("button", { name: "Export CSV" }));

    expect(await screen.findByText("Exported 1500 employees to CSV.")).toBeInTheDocument();
    const rows = vi.mocked(downloadCsv).mock.calls[0][2];
    expect(new Set(rows.map(([name]) => name)).size).toBe(1500);
  });

  it("goes back to the first page for another filter, with one question", async () => {
    const questions = openDirectory(60);
    await screen.findByText("Miner 1");
    await userEvent.click(screen.getByRole("button", { name: "Next" }));
    await screen.findByText("Miner 26");
    questions.length = 0;

    await userEvent.selectOptions(screen.getByLabelText("Status"), "active");

    expect(await screen.findByText("Miner 1")).toBeInTheDocument();
    expect(questions).toEqual([{ search: undefined, role: undefined, isActive: true, page: 1, pageSize: 25 }]);
  });

  it("says that nobody matches the filters, not that there are no employees", async () => {
    openDirectory(3, (query) => query.role !== EmployeeRole.Medical);
    await screen.findByText("Miner 1");

    await userEvent.selectOptions(screen.getByLabelText("Role"), "Medical");

    expect(await screen.findByText("No employees match your filters.")).toBeInTheDocument();
  });

  it("removes someone's manager only when asked to, not when no number was filled in", async () => {
    openDirectory(1);
    const patch = vi.spyOn(apiClient, "patch").mockResolvedValue({ data: {} });
    await screen.findByText("Miner 1");
    await userEvent.click(screen.getByRole("button", { name: "Set manager" }));
    expect(rowOf("Miner 1").getByRole("button", { name: "Save" })).toBeDisabled();

    await userEvent.click(rowOf("Miner 1").getByRole("button", { name: "Remove" }));

    expect(await screen.findByText("Manager removed.")).toBeInTheDocument();
    expect(patch).toHaveBeenCalledWith("/employees/employee-1/manager", { managerEmployeeNumber: undefined });
  });
});
