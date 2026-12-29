import { useState } from "react";
import { AcknowledgmentPanel } from "./AcknowledgmentPanel";
import { AttachmentsPanel } from "./AttachmentsPanel";
import { ConfirmDialog } from "./ConfirmDialog";
import { LegalAppointmentStatusBadge } from "./LegalAppointmentStatusBadge";
import { EmptyNote } from "./LoadStatus";
import { formatDate } from "../lib/format";
import { AcknowledgmentEntityType } from "../types/acknowledgment";
import { AttachmentEntityType } from "../types/attachment";
import { LegalAppointmentTypeLabels, type LegalAppointmentDto } from "../types/legalAppointment";

interface LegalAppointmentRevokeQueueProps {
  items: LegalAppointmentDto[];
  isBusy: boolean;
  canManage: boolean;
  onRevoke: (id: string) => Promise<boolean>;
}

export function LegalAppointmentRevokeQueue({ items, isBusy, canManage, onRevoke }: LegalAppointmentRevokeQueueProps) {
  const [toRevoke, setToRevoke] = useState<LegalAppointmentDto | null>(null);

  async function confirmRevoke(id: string) {
    await onRevoke(id);
    setToRevoke(null);
  }

  return (
    <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
      <div className="border-b border-slate-200 px-6 py-4">
        <h3 className="text-sm font-semibold text-slate-900">
          Active and expired appointments{canManage && " — revoke if needed"}
        </h3>
      </div>
      {items.length === 0 ? (
        <EmptyNote>No active appointments.</EmptyNote>
      ) : (
        <ul className="divide-y divide-slate-100">
          {items.map((item) => (
            <li key={item.id} className="px-6 py-4">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="text-sm font-medium text-slate-900">{item.employeeName}</p>
                    <LegalAppointmentStatusBadge status={item.status} />
                  </div>
                  <p className="text-sm text-slate-600">
                    {LegalAppointmentTypeLabels[item.appointmentType]} — Appointed by {item.appointedBy} —{" "}
                    {formatDate(item.validFrom)} to {formatDate(item.validTo)}
                  </p>
                </div>
                {canManage && (
                  <button
                    type="button"
                    disabled={isBusy}
                    onClick={() => setToRevoke(item)}
                    className="rounded-md bg-red-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-red-500 disabled:opacity-50"
                  >
                    Revoke
                  </button>
                )}
              </div>
              {canManage && (
                <AttachmentsPanel
                  entityType={AttachmentEntityType.LegalAppointment}
                  entityId={item.id}
                  canUpload={false}
                  compact
                />
              )}
              <AcknowledgmentPanel entityType={AcknowledgmentEntityType.LegalAppointment} entityId={item.id} />
            </li>
          ))}
        </ul>
      )}

      {toRevoke && (
        <ConfirmDialog
          title="Revoke appointment?"
          message={`${toRevoke.employeeName} will no longer be appointed as ${LegalAppointmentTypeLabels[toRevoke.appointmentType]}. This can't be undone.`}
          confirmLabel="Revoke"
          isBusy={isBusy}
          onConfirm={() => void confirmRevoke(toRevoke.id)}
          onCancel={() => setToRevoke(null)}
        />
      )}
    </div>
  );
}
