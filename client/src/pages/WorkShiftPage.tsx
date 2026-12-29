import { useCallback, useRef, useState } from "react";
import { useAuth } from "../auth/AuthContext";
import { attachToSaved } from "../api/attachments";
import { extractErrorMessage } from "../api/client";
import {
  getMyShiftChangeRequests,
  getPendingHRApprovals,
  getPendingLineManagerApprovals,
  hrReview,
  lineManagerReview,
  submitShiftChangeRequest,
} from "../api/workShift";
import { createScheduleDocument, deleteScheduleDocument, getScheduleDocuments } from "../api/scheduleDocuments";
import { AttachmentInput, type AttachmentInputHandle } from "../components/AttachmentInput";
import { AttachmentsPanel } from "../components/AttachmentsPanel";
import { ConfirmDialog } from "../components/ConfirmDialog";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { ShiftApprovalQueue } from "../components/ShiftApprovalQueue";
import { StatusBadge } from "../components/StatusBadge";
import { StepForm, type WizardStep } from "../components/StepForm";
import { useToast } from "../components/ToastProvider";
import { formatDate, formatDateTime } from "../lib/format";
import { useAction } from "../lib/useAction";
import { useLoad } from "../lib/useLoad";
import { AttachmentEntityType } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import type { PostedScheduleDocumentDto } from "../types/scheduleDocument";
import { ShiftType, ShiftTypeLabels, type ShiftChangeRequestDto } from "../types/workShift";

interface ShiftRequestForm {
  requestedShiftDate: string;
  requestedShiftType: ShiftType;
  reason: string;
  comments: string;
}

const initialForm: ShiftRequestForm = {
  requestedShiftDate: "",
  requestedShiftType: ShiftType.Day,
  reason: "",
  comments: "",
};

export function WorkShiftPage() {
  const { session } = useAuth();
  const { showSuccess } = useToast();
  const isLineManager = session?.role === EmployeeRole.LineManager;
  const isHR = session?.role === EmployeeRole.HR;

  const [myRequests, setMyRequests] = useState<ShiftChangeRequestDto[]>([]);
  const [lineManagerQueue, setLineManagerQueue] = useState<ShiftChangeRequestDto[]>([]);
  const [hrQueue, setHrQueue] = useState<ShiftChangeRequestDto[]>([]);
  const [form, setForm] = useState(initialForm);
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  const [scheduleDocuments, setScheduleDocuments] = useState<PostedScheduleDocumentDto[]>([]);
  const [scheduleTitle, setScheduleTitle] = useState("");
  const [scheduleFile, setScheduleFile] = useState<File | null>(null);
  const [isPostingSchedule, setIsPostingSchedule] = useState(false);
  const [scheduleError, setScheduleError] = useState<string | null>(null);
  const [scheduleToRemove, setScheduleToRemove] = useState<PostedScheduleDocumentDto | null>(null);
  const scheduleFileInputRef = useRef<AttachmentInputHandle>(null);

  const load = useCallback(async () => {
    const requests: Promise<unknown>[] = [
      getMyShiftChangeRequests().then(setMyRequests),
      getScheduleDocuments().then(setScheduleDocuments),
    ];
    if (isLineManager) requests.push(getPendingLineManagerApprovals().then(setLineManagerQueue));
    if (isHR) requests.push(getPendingHRApprovals().then(setHrQueue));
    await Promise.all(requests);
  }, [isLineManager, isHR]);
  const page = useLoad(load);
  const { isBusy, act } = useAction(page.reload);

  async function handleSubmit() {
    setError(null);
    setIsSubmitting(true);
    try {
      await submitShiftChangeRequest({
        requestedShiftDate: form.requestedShiftDate,
        requestedShiftType: form.requestedShiftType,
        reason: form.reason,
        comments: form.comments || undefined,
      });
      setForm(initialForm);
      showSuccess("Your shift change request was submitted.");
      await page.reload();
      return true;
    } catch (err) {
      setError(extractErrorMessage(err));
      return false;
    } finally {
      setIsSubmitting(false);
    }
  }

  const steps: WizardStep[] = [
    {
      title: "Shift",
      validate: () => (!form.requestedShiftDate ? "Please fill in all fields." : null),
      content: (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Requested date
            <input
              type="date"
              required
              value={form.requestedShiftDate}
              onChange={(e) => setForm((prev) => ({ ...prev, requestedShiftDate: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>

          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Shift
            <select
              value={form.requestedShiftType}
              onChange={(e) =>
                setForm((prev) => ({ ...prev, requestedShiftType: Number(e.target.value) as ShiftType }))
              }
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              {Object.entries(ShiftTypeLabels).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>
        </div>
      ),
    },
    {
      title: "Reason",
      validate: () => (!form.reason ? "Please fill in all fields." : null),
      content: (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm text-slate-700 sm:col-span-2">
            Reason
            <input
              required
              value={form.reason}
              onChange={(e) => setForm((prev) => ({ ...prev, reason: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>

          <label className="flex flex-col gap-1 text-sm text-slate-700 sm:col-span-2">
            Comments (optional)
            <textarea
              value={form.comments}
              onChange={(e) => setForm((prev) => ({ ...prev, comments: e.target.value }))}
              rows={2}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
        </div>
      ),
    },
  ];

  function handleReject(review: typeof lineManagerReview, id: string, reason: string) {
    return act(() => review(id, { approve: false, rejectionReason: reason || undefined }));
  }

  async function handlePostScheduleDocument() {
    if (!scheduleTitle.trim()) {
      setScheduleError("Give the schedule a title, e.g. \"Week 34 Roster\".");
      return;
    }
    setScheduleError(null);
    setIsPostingSchedule(true);
    try {
      const document = await createScheduleDocument({ title: scheduleTitle.trim() });
      const problem = await attachToSaved(
        "The schedule was posted",
        AttachmentEntityType.WorkShiftSchedule,
        document.id,
        scheduleFile,
      );
      setScheduleTitle("");
      setScheduleFile(null);
      scheduleFileInputRef.current?.clear();
      setScheduleError(problem);
      await page.reload();
    } catch (err) {
      setScheduleError(extractErrorMessage(err));
    } finally {
      setIsPostingSchedule(false);
    }
  }

  async function handleRemoveSchedule(id: string) {
    await act(() => deleteScheduleDocument(id));
    setScheduleToRemove(null);
  }

  return (
    <LoadStatus state={page} className="stagger-children flex flex-col gap-6">
      {isHR && (
        <div className="rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
          <h3 className="mb-1 text-sm font-semibold text-slate-900">Post a schedule</h3>
          <p className="mb-4 text-xs text-slate-500">
            Upload the roster as a document (PDF or image) — everyone can view and download it below.
          </p>
          <div className="flex flex-wrap items-end gap-3">
            <label className="flex flex-1 min-w-[220px] flex-col gap-1 text-sm text-slate-700">
              Title
              <input
                value={scheduleTitle}
                onChange={(e) => setScheduleTitle(e.target.value)}
                placeholder="e.g. Week 34 Roster"
                className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
            <label className="flex flex-1 min-w-[220px] flex-col gap-1 text-sm text-slate-700">
              Attachment (optional)
              <AttachmentInput ref={scheduleFileInputRef} file={scheduleFile} onSelect={setScheduleFile} />
            </label>
            <button
              type="button"
              disabled={isPostingSchedule}
              onClick={handlePostScheduleDocument}
              className="rounded-md bg-gold-600 px-4 py-2 text-sm font-medium text-white hover:bg-gold-500 disabled:opacity-50"
            >
              {isPostingSchedule ? "Posting..." : "Post schedule"}
            </button>
          </div>
          {scheduleError && <p className="mt-2 text-sm text-red-600">{scheduleError}</p>}
        </div>
      )}

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">Posted schedules</h3>
        </div>
        {scheduleDocuments.length === 0 ? (
          <EmptyNote>No schedules posted yet.</EmptyNote>
        ) : (
          <ul className="divide-y divide-slate-100">
            {scheduleDocuments.map((doc) => (
              <li key={doc.id} className="px-6 py-4">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div>
                    <p className="text-sm font-medium text-slate-900">{doc.title}</p>
                    <p className="text-xs text-slate-500">
                      Posted by {doc.postedByName} — {formatDateTime(doc.postedAtUtc)}
                    </p>
                  </div>
                  {isHR && (
                    <button
                      type="button"
                      disabled={isBusy}
                      onClick={() => setScheduleToRemove(doc)}
                      className="text-xs font-medium text-red-600 hover:underline disabled:opacity-50"
                    >
                      Remove
                    </button>
                  )}
                </div>
                <AttachmentsPanel entityType={AttachmentEntityType.WorkShiftSchedule} entityId={doc.id} canUpload={isHR} />
              </li>
            ))}
          </ul>
        )}

        {scheduleToRemove && (
          <ConfirmDialog
            title="Remove schedule?"
            message={`"${scheduleToRemove.title}" and its files will no longer be there for anyone. This can't be undone.`}
            confirmLabel="Remove"
            isBusy={isBusy}
            onConfirm={() => void handleRemoveSchedule(scheduleToRemove.id)}
            onCancel={() => setScheduleToRemove(null)}
          />
        )}
      </div>

      {isLineManager && (
        <ShiftApprovalQueue
          title="Pending my approval (Line Manager)"
          items={lineManagerQueue}
          isBusy={isBusy}
          currentEmployeeId={session?.employeeId}
          onApprove={(id) => act(() => lineManagerReview(id, { approve: true }))}
          onReject={(id, reason) => handleReject(lineManagerReview, id, reason)}
        />
      )}

      {isHR && (
        <ShiftApprovalQueue
          title="Pending HR approval"
          items={hrQueue}
          isBusy={isBusy}
          currentEmployeeId={session?.employeeId}
          onApprove={(id) => act(() => hrReview(id, { approve: true }))}
          onReject={(id, reason) => handleReject(hrReview, id, reason)}
        />
      )}

      <div className="rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
        <h3 className="mb-4 text-sm font-semibold text-slate-900">Request a shift change</h3>
        <StepForm
          steps={steps}
          onSubmit={handleSubmit}
          submitLabel="Submit request"
          submittingLabel="Submitting..."
          isSubmitting={isSubmitting}
          error={error}
        />
      </div>

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">My requests</h3>
        </div>
        {myRequests.length === 0 ? (
          <EmptyNote>No shift change requests yet.</EmptyNote>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[40rem] text-left text-sm">
              <thead>
                <tr className="text-xs uppercase tracking-wide text-slate-500">
                  <th className="px-6 py-2 font-medium">Requested date</th>
                  <th className="px-6 py-2 font-medium">Shift</th>
                  <th className="px-6 py-2 font-medium">Status</th>
                  <th className="px-6 py-2 font-medium">Submitted</th>
                  <th className="px-6 py-2 font-medium">Rejection reason</th>
                </tr>
              </thead>
              <tbody>
                {myRequests.map((request) => (
                  <tr key={request.id} className="border-t border-slate-100">
                    <td className="px-6 py-2 text-slate-700">{formatDate(request.requestedShiftDate)}</td>
                    <td className="px-6 py-2 text-slate-700">{ShiftTypeLabels[request.requestedShiftType]}</td>
                    <td className="px-6 py-2">
                      <StatusBadge status={request.status} />
                    </td>
                    <td className="px-6 py-2 text-slate-700">{formatDateTime(request.createdAtUtc)}</td>
                    <td className="px-6 py-2 text-slate-500">{request.rejectionReason ?? "—"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </LoadStatus>
  );
}
