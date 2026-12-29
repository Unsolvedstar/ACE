import { useState } from "react";
import { EmptyNote } from "./LoadStatus";
import { OwnRequestNote } from "./OwnRequestNote";
import { formatDate } from "../lib/format";
import { ShiftTypeLabels, type ShiftChangeRequestDto } from "../types/workShift";

interface ShiftApprovalQueueProps {
  title: string;
  items: ShiftChangeRequestDto[];
  isBusy: boolean;
  currentEmployeeId: string | undefined;
  onApprove: (id: string) => Promise<boolean>;
  /** Resolves to whether it worked. What was typed or drawn stays there if it didn't. */
  onReject: (id: string, reason: string) => Promise<boolean>;
}

export function ShiftApprovalQueue({
  title,
  items,
  isBusy,
  currentEmployeeId,
  onApprove,
  onReject,
}: ShiftApprovalQueueProps) {
  const [rejectingId, setRejectingId] = useState<string | null>(null);
  const [reason, setReason] = useState("");

  function startReject(id: string) {
    setRejectingId(id);
    setReason("");
  }

  async function confirmReject(id: string) {
    if (await onReject(id, reason)) setRejectingId(null);
  }

  return (
    <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
      <div className="border-b border-slate-200 px-6 py-4">
        <h3 className="text-sm font-semibold text-slate-900">{title}</h3>
      </div>
      {items.length === 0 ? (
        <EmptyNote>Nothing pending approval.</EmptyNote>
      ) : (
        <ul className="divide-y divide-slate-100">
          {items.map((item) => (
            <li key={item.id} className="px-6 py-4">
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div>
                  <p className="flex items-center gap-2 text-sm font-medium text-slate-900">
                    {item.employeeName}
                    {item.isDirectReport && (
                      <span className="rounded-full bg-gold-500/10 px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-gold-700">
                        My team
                      </span>
                    )}
                  </p>
                  <p className="text-sm text-slate-600">
                    {formatDate(item.requestedShiftDate)} — {ShiftTypeLabels[item.requestedShiftType]} shift
                  </p>
                  <p className="mt-1 text-xs text-slate-500">Reason: {item.reason}</p>
                  {item.comments && <p className="text-xs text-slate-500">Comments: {item.comments}</p>}
                </div>
                {item.employeeId === currentEmployeeId ? (
                  <OwnRequestNote />
                ) : (
                  <div className="flex gap-2">
                    <button
                      type="button"
                      disabled={isBusy}
                      onClick={() => onApprove(item.id)}
                      className="rounded-md bg-emerald-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-emerald-500 disabled:opacity-50"
                    >
                      Approve
                    </button>
                    <button
                      type="button"
                      disabled={isBusy}
                      onClick={() => startReject(item.id)}
                      className="rounded-md bg-red-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-red-500 disabled:opacity-50"
                    >
                      Reject
                    </button>
                  </div>
                )}
              </div>

              {rejectingId === item.id && (
                <div className="mt-3 flex flex-wrap items-center gap-2">
                  <input
                    type="text"
                    placeholder="Reason for rejection (optional)"
                    value={reason}
                    onChange={(e) => setReason(e.target.value)}
                    className="min-w-[240px] flex-1 rounded-md border border-slate-300 px-2 py-1 text-xs focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
                  />
                  <button
                    type="button"
                    disabled={isBusy}
                    onClick={() => confirmReject(item.id)}
                    className="rounded-md bg-red-600 px-3 py-1 text-xs font-medium text-white hover:bg-red-500 disabled:opacity-50"
                  >
                    Confirm reject
                  </button>
                  <button
                    type="button"
                    onClick={() => setRejectingId(null)}
                    className="text-xs text-slate-500 hover:underline"
                  >
                    Cancel
                  </button>
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
