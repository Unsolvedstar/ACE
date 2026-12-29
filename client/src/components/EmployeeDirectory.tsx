import { useCallback, useEffect, useState } from "react";
import { Download } from "lucide-react";
import { extractErrorMessage } from "../api/client";
import {
  dismissRequestedRole,
  getEmployees,
  setEmployeeActiveStatus,
  setEmployeeManager,
  setEmployeeRole,
} from "../api/employees";
import { downloadCsv } from "../lib/csv";
import { today } from "../lib/format";
import { useLoad } from "../lib/useLoad";
import { Badge } from "./Badge";
import { ConfirmDialog } from "./ConfirmDialog";
import { EmptyNote, LoadStatus } from "./LoadStatus";
import { RoleRequestQueue } from "./RoleRequestQueue";
import { useToast } from "./ToastProvider";
import { EmployeeRole, EmployeeRoleLabels } from "../types/auth";
import type { EmployeeSummaryDto } from "../types/employee";
import { sanitizeEmployeeNumber } from "../utils/textInput";

interface EmployeeDirectoryProps {
  canManage: boolean;
  /** Grant/dismiss pending role requests — HR has this via canManage; Executive gets it without full admin rights. */
  canApproveRoleRequests?: boolean;
}

const PAGE_SIZE = 25;
// The most that the server returns at once.
const EXPORT_PAGE_SIZE = 1000;

interface Filters {
  search: string;
  role: EmployeeRole | "all";
  status: "all" | "active" | "inactive";
}

const noFilters: Filters = { search: "", role: "all", status: "all" };

function toQuery({ search, role, status }: Filters) {
  return {
    search: search || undefined,
    role: role === "all" ? undefined : role,
    isActive: status === "all" ? undefined : status === "active",
  };
}

async function getAllMatching(filters: Filters): Promise<EmployeeSummaryDto[]> {
  const employees: EmployeeSummaryDto[] = [];
  for (let page = 1; ; page += 1) {
    const { items, totalCount } = await getEmployees({ ...toQuery(filters), page, pageSize: EXPORT_PAGE_SIZE });
    employees.push(...items);
    if (items.length === 0 || employees.length >= totalCount) return employees;
  }
}

export function EmployeeDirectory({ canManage, canApproveRoleRequests = canManage }: EmployeeDirectoryProps) {
  const { showSuccess, showError } = useToast();
  const [employees, setEmployees] = useState<EmployeeSummaryDto[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  // Together, because another filter always starts at the first page again.
  const [{ filters, page }, setQuery] = useState({ filters: noFilters, page: 1 });
  const [busyId, setBusyId] = useState<string | null>(null);
  const [editingManagerId, setEditingManagerId] = useState<string | null>(null);
  const [managerNumberInput, setManagerNumberInput] = useState("");
  const [editingRoleId, setEditingRoleId] = useState<string | null>(null);
  const [roleInput, setRoleInput] = useState<EmployeeRole>(EmployeeRole.Employee);
  const [searchInput, setSearchInput] = useState("");
  const [confirmDeactivate, setConfirmDeactivate] = useState<EmployeeSummaryDto | null>(null);
  const [pendingRequests, setPendingRequests] = useState<EmployeeSummaryDto[]>([]);

  const changeFilters = useCallback((changes: Partial<Filters>) => {
    setQuery((prev) => {
      const next = { ...prev.filters, ...changes };
      const isSame = next.search === prev.filters.search && next.role === prev.filters.role && next.status === prev.filters.status;
      return isSame ? prev : { filters: next, page: 1 };
    });
  }, []);

  const goToPage = (next: number) => setQuery((prev) => ({ ...prev, page: next }));

  // Debounce free-text search so we don't fire a request on every keystroke.
  useEffect(() => {
    const timeout = setTimeout(() => changeFilters({ search: searchInput.trim() }), 300);
    return () => clearTimeout(timeout);
  }, [searchInput, changeFilters]);

  const load = useCallback(
    async (isCurrent: () => boolean) => {
      const data = await getEmployees({ ...toQuery(filters), page, pageSize: PAGE_SIZE });
      if (!isCurrent()) return;
      setEmployees(data.items);
      setTotalCount(data.totalCount);
    },
    [filters, page],
  );
  const directory = useLoad(load);

  const loadPendingRequests = useCallback(async () => {
    if (!canApproveRoleRequests) return;
    const data = await getEmployees({ hasRequestedRole: true, pageSize: 100 });
    setPendingRequests(data.items);
  }, [canApproveRoleRequests]);
  const roleRequests = useLoad(loadPendingRequests);

  const reloadAll = () => Promise.all([directory.reload(), roleRequests.reload()]);

  const totalPages = Math.max(1, Math.ceil(totalCount / PAGE_SIZE));

  function handleToggleActiveClick(employee: EmployeeSummaryDto) {
    if (employee.isActive) {
      setConfirmDeactivate(employee);
    } else {
      void handleToggleActive(employee);
    }
  }

  async function handleToggleActive(employee: EmployeeSummaryDto) {
    setBusyId(employee.id);
    try {
      await setEmployeeActiveStatus(employee.id, { isActive: !employee.isActive });
      showSuccess(`${employee.fullName} was ${employee.isActive ? "deactivated" : "reactivated"}.`);
      await reloadAll();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setBusyId(null);
      setConfirmDeactivate(null);
    }
  }

  function startEditManager(employee: EmployeeSummaryDto) {
    setEditingManagerId(employee.id);
    setManagerNumberInput("");
  }

  async function saveManager(employeeId: string, managerEmployeeNumber: string | undefined) {
    setBusyId(employeeId);
    try {
      await setEmployeeManager(employeeId, { managerEmployeeNumber });
      showSuccess(managerEmployeeNumber ? "Manager updated." : "Manager removed.");
      setEditingManagerId(null);
      setManagerNumberInput("");
      await reloadAll();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setBusyId(null);
    }
  }

  function startEditRole(employee: EmployeeSummaryDto) {
    setEditingRoleId(employee.id);
    setRoleInput(employee.role);
  }

  async function handleExportCsv() {
    try {
      // Export every row matching the current filters, not just the page on screen.
      const matching = await getAllMatching(filters);
      downloadCsv(
        `employee-directory-${today()}.csv`,
        ["Name", "Employee #", "Email", "Job title", "Role", "Site", "Manager", "Status"],
        matching.map((e) => [
          e.fullName,
          e.employeeNumber,
          e.email,
          e.jobTitle,
          EmployeeRoleLabels[e.role],
          e.siteName,
          e.managerName ?? "",
          e.isActive ? "Active" : "Inactive",
        ]),
      );
      showSuccess(`Exported ${matching.length} employee${matching.length === 1 ? "" : "s"} to CSV.`);
    } catch (err) {
      showError(extractErrorMessage(err));
    }
  }

  async function confirmEditRole(employeeId: string) {
    setBusyId(employeeId);
    try {
      await setEmployeeRole(employeeId, { role: roleInput });
      showSuccess("Role updated.");
      setEditingRoleId(null);
      await reloadAll();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setBusyId(null);
    }
  }

  async function handleGrantRequestedRole(employee: EmployeeSummaryDto) {
    if (employee.requestedRole === null) return;
    setBusyId(employee.id);
    try {
      await setEmployeeRole(employee.id, { role: employee.requestedRole });
      showSuccess(`${employee.fullName} was granted the ${EmployeeRoleLabels[employee.requestedRole]} role.`);
      await reloadAll();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setBusyId(null);
    }
  }

  async function handleDismissRequestedRole(employee: EmployeeSummaryDto) {
    setBusyId(employee.id);
    try {
      await dismissRequestedRole(employee.id);
      showSuccess(`Dismissed ${employee.fullName}'s role request.`);
      await reloadAll();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setBusyId(null);
    }
  }

  return (
    <div className="flex flex-col gap-6">
      {canApproveRoleRequests && (
        <LoadStatus state={roleRequests}>
          <RoleRequestQueue
            items={pendingRequests}
            isBusy={busyId !== null}
            onGrant={handleGrantRequestedRole}
            onDismiss={handleDismissRequestedRole}
          />
        </LoadStatus>
      )}

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">Employee directory</h3>
          <div className="flex flex-wrap items-center gap-2">
            <input
              type="text"
              placeholder="Search name, #, email, title..."
              value={searchInput}
              onChange={(e) => setSearchInput(e.target.value)}
              className="w-56 rounded-md border border-slate-300 px-2 py-1.5 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
            <select
              aria-label="Role"
              value={filters.role}
              onChange={(e) =>
                changeFilters({ role: e.target.value === "all" ? "all" : (Number(e.target.value) as EmployeeRole) })
              }
              className="rounded-md border border-slate-300 px-2 py-1.5 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              <option value="all">All roles</option>
              {Object.entries(EmployeeRoleLabels).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
            <select
              aria-label="Status"
              value={filters.status}
              onChange={(e) => changeFilters({ status: e.target.value as Filters["status"] })}
              className="rounded-md border border-slate-300 px-2 py-1.5 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              <option value="all">All statuses</option>
              <option value="active">Active</option>
              <option value="inactive">Inactive</option>
            </select>
            <button
              type="button"
              onClick={handleExportCsv}
              className="flex items-center gap-1.5 rounded-md border border-slate-300 px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50"
            >
              <Download className="h-3.5 w-3.5" />
              Export CSV
            </button>
          </div>
        </div>

        <LoadStatus state={directory}>
          {employees.length === 0 ? (
            <EmptyNote>
              {filters.search || filters.role !== "all" || filters.status !== "all"
                ? "No employees match your filters."
                : "No employees on record."}
            </EmptyNote>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[64rem] text-left text-sm">
                <thead>
                  <tr className="text-xs uppercase tracking-wide text-slate-500">
                    <th className="px-6 py-2 font-medium">Name</th>
                    <th className="px-6 py-2 font-medium">Employee #</th>
                    <th className="px-6 py-2 font-medium">Email</th>
                    <th className="px-6 py-2 font-medium">Job title</th>
                    <th className="px-6 py-2 font-medium">Role</th>
                    <th className="px-6 py-2 font-medium">Site</th>
                    <th className="px-6 py-2 font-medium">Manager</th>
                    <th className="px-6 py-2 font-medium">Status</th>
                    {canManage && <th className="px-6 py-2 font-medium">Actions</th>}
                  </tr>
                </thead>
                <tbody>
                  {employees.map((employee) => (
                    <tr key={employee.id} className="border-t border-slate-100">
                      <td className="px-6 py-2 text-slate-700">{employee.fullName}</td>
                      <td className="px-6 py-2 text-slate-700">{employee.employeeNumber}</td>
                      <td className="px-6 py-2 text-slate-500">{employee.email}</td>
                      <td className="px-6 py-2 text-slate-700">{employee.jobTitle}</td>
                      <td className="px-6 py-2 text-slate-700">
                        {editingRoleId === employee.id ? (
                          <div className="flex items-center gap-1">
                            <select
                              value={roleInput}
                              onChange={(e) => setRoleInput(Number(e.target.value) as EmployeeRole)}
                              className="rounded-md border border-slate-300 px-2 py-1 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
                            >
                              {Object.entries(EmployeeRoleLabels).map(([value, label]) => (
                                <option key={value} value={value}>
                                  {label}
                                </option>
                              ))}
                            </select>
                            <button
                              type="button"
                              disabled={busyId === employee.id}
                              onClick={() => confirmEditRole(employee.id)}
                              className="rounded-md bg-gold-600 px-2 py-1 text-xs font-medium text-white hover:bg-gold-500 disabled:opacity-50"
                            >
                              Save
                            </button>
                            <button
                              type="button"
                              onClick={() => setEditingRoleId(null)}
                              className="text-xs text-slate-500 hover:underline"
                            >
                              Cancel
                            </button>
                          </div>
                        ) : (
                          EmployeeRoleLabels[employee.role]
                        )}
                      </td>
                      <td className="px-6 py-2 text-slate-700">{employee.siteName}</td>
                      <td className="px-6 py-2 text-slate-700">
                        {editingManagerId === employee.id ? (
                          <div className="flex items-center gap-1">
                            <input
                              type="text"
                              placeholder="Employee #"
                              value={managerNumberInput}
                              onChange={(e) => setManagerNumberInput(sanitizeEmployeeNumber(e.target.value))}
                              className="w-28 rounded-md border border-slate-300 px-2 py-1 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
                            />
                            <button
                              type="button"
                              disabled={busyId === employee.id || !managerNumberInput}
                              onClick={() => saveManager(employee.id, managerNumberInput)}
                              className="rounded-md bg-gold-600 px-2 py-1 text-xs font-medium text-white hover:bg-gold-500 disabled:opacity-50"
                            >
                              Save
                            </button>
                            {employee.managerId && (
                              <button
                                type="button"
                                disabled={busyId === employee.id}
                                onClick={() => saveManager(employee.id, undefined)}
                                className="text-xs text-red-600 hover:underline disabled:opacity-50"
                              >
                                Remove
                              </button>
                            )}
                            <button
                              type="button"
                              onClick={() => setEditingManagerId(null)}
                              className="text-xs text-slate-500 hover:underline"
                            >
                              Cancel
                            </button>
                          </div>
                        ) : (
                          employee.managerName ?? "—"
                        )}
                      </td>
                      <td className="px-6 py-2">
                        <Badge label={employee.isActive ? "Active" : "Inactive"} tone={employee.isActive ? "emerald" : "red"} />
                      </td>
                      {canManage && (
                        <td className="px-6 py-2">
                          <div className="flex gap-2">
                            <button
                              type="button"
                              disabled={busyId === employee.id}
                              onClick={() => handleToggleActiveClick(employee)}
                              className="rounded-md border border-slate-300 px-3 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50"
                            >
                              {employee.isActive ? "Deactivate" : "Reactivate"}
                            </button>
                            {editingManagerId !== employee.id && (
                              <button
                                type="button"
                                onClick={() => startEditManager(employee)}
                                className="rounded-md border border-slate-300 px-3 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50"
                              >
                                Set manager
                              </button>
                            )}
                            {editingRoleId !== employee.id && (
                              <button
                                type="button"
                                onClick={() => startEditRole(employee)}
                                className="rounded-md border border-slate-300 px-3 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50"
                              >
                                Set role
                              </button>
                            )}
                          </div>
                        </td>
                      )}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {totalCount > 0 && (
            <div className="flex items-center justify-between border-t border-slate-200 px-6 py-3 text-xs text-slate-500">
              <span>
                Showing {(page - 1) * PAGE_SIZE + 1}–{Math.min(page * PAGE_SIZE, totalCount)} of {totalCount}
              </span>
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  disabled={page <= 1}
                  onClick={() => goToPage(page - 1)}
                  className="rounded-md border border-slate-300 px-3 py-1 font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  Previous
                </button>
                <span>
                  Page {page} of {totalPages}
                </span>
                <button
                  type="button"
                  disabled={page >= totalPages}
                  onClick={() => goToPage(page + 1)}
                  className="rounded-md border border-slate-300 px-3 py-1 font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  Next
                </button>
              </div>
            </div>
          )}
        </LoadStatus>

        {confirmDeactivate && (
          <ConfirmDialog
            title="Deactivate employee?"
            message={`${confirmDeactivate.fullName} will lose access to the portal. You can reactivate them at any time.`}
            confirmLabel="Deactivate"
            isBusy={busyId === confirmDeactivate.id}
            onConfirm={() => handleToggleActive(confirmDeactivate)}
            onCancel={() => setConfirmDeactivate(null)}
          />
        )}
      </div>
    </div>
  );
}
