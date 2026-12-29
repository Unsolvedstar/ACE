import { useCallback, useState } from "react";
import { Check } from "lucide-react";
import { getEmployeeDirectoryLite } from "../../api/employees";
import { useLoad } from "../../lib/useLoad";
import { EmptyNote, LoadStatus } from "../LoadStatus";
import { PersonAvatar } from "./PersonAvatar";
import type { EmployeeLiteDto } from "../../types/board";

interface BoardMemberPickerProps {
  selectedIds: string[];
  onChange: (ids: string[]) => void;
  /** Excluded from the pickable list — e.g. the current user (added automatically) or existing board members. */
  excludeEmployeeIds?: string[];
}

export function BoardMemberPicker({ selectedIds, onChange, excludeEmployeeIds = [] }: BoardMemberPickerProps) {
  const [employees, setEmployees] = useState<EmployeeLiteDto[]>([]);
  const [search, setSearch] = useState("");
  const load = useCallback(async () => setEmployees(await getEmployeeDirectoryLite()), []);
  const directory = useLoad(load);

  function toggle(id: string) {
    onChange(selectedIds.includes(id) ? selectedIds.filter((existing) => existing !== id) : [...selectedIds, id]);
  }

  const pickable = employees.filter((e) => !excludeEmployeeIds.includes(e.id));
  const term = search.trim().toLowerCase();
  // Those already selected stay in sight, whatever is typed.
  const shown = pickable.filter(
    (e) => selectedIds.includes(e.id) || `${e.fullName} ${e.jobTitle}`.toLowerCase().includes(term),
  );

  return (
    <LoadStatus state={directory} className="flex flex-col gap-2">
      {pickable.length === 0 ? (
        <EmptyNote className="text-sm text-slate-500">No other employees found.</EmptyNote>
      ) : (
        <>
          <input
            type="search"
            aria-label="Search people"
            placeholder="Search by name or job title..."
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            onKeyDown={(e) => {
              // This is often part of a form, which the Enter key would send.
              if (e.key === "Enter") e.preventDefault();
            }}
            className="rounded-lg border border-slate-200 bg-slate-50 px-3 py-2 text-sm text-slate-900 placeholder:text-slate-400 focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
          />
          <div className="flex max-h-60 flex-wrap gap-2 overflow-y-auto p-0.5">
            {shown.length === 0 && <p className="text-sm text-slate-500">Nobody matches your search.</p>}
            {shown.map((employee) => {
              const isSelected = selectedIds.includes(employee.id);
              return (
                <button
                  key={employee.id}
                  type="button"
                  aria-pressed={isSelected}
                  onClick={() => toggle(employee.id)}
                  title={employee.jobTitle}
                  className={`flex items-center gap-1.5 rounded-full border px-2 py-1 text-xs font-medium transition-all ${
                    isSelected
                      ? "border-gold-600 bg-gold-500/10 text-gold-700"
                      : "border-slate-300 bg-slate-50 text-slate-600 hover:border-slate-400"
                  }`}
                >
                  <span className="relative">
                    <PersonAvatar name={employee.fullName} size={22} />
                    {isSelected && (
                      <span className="absolute -bottom-0.5 -right-0.5 flex h-3.5 w-3.5 items-center justify-center rounded-full border border-slate-50 bg-gold-600">
                        <Check className="h-2 w-2 text-white" />
                      </span>
                    )}
                  </span>
                  {employee.fullName}
                </button>
              );
            })}
          </div>
        </>
      )}
    </LoadStatus>
  );
}
