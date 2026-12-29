import { useCallback, useState } from "react";
import { useAuth } from "../auth/AuthContext";
import { extractErrorMessage } from "../api/client";
import { getAllIncidentReports, getMyIncidentReports, submitIncidentReport, updateIncidentStatus } from "../api/incidents";
import { AttachmentsPanel } from "../components/AttachmentsPanel";
import { IncidentReviewHistory } from "../components/IncidentReviewHistory";
import { IncidentReviewQueue } from "../components/IncidentReviewQueue";
import { IncidentSeverityBadge } from "../components/IncidentSeverityBadge";
import { IncidentStatusBadge } from "../components/IncidentStatusBadge";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { StepForm, type WizardStep } from "../components/StepForm";
import { useToast } from "../components/ToastProvider";
import { formatDateTime } from "../lib/format";
import { useAction } from "../lib/useAction";
import { useLoad } from "../lib/useLoad";
import { AttachmentEntityType } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import { IncidentSeverity, IncidentSeverityLabels, type IncidentReportDto } from "../types/incident";

interface IncidentForm {
  title: string;
  severity: IncidentSeverity;
  location: string;
  occurredAt: string;
  description: string;
}

function nowForDateTimeLocal(): string {
  const now = new Date();
  now.setSeconds(0, 0);
  now.setMinutes(now.getMinutes() - now.getTimezoneOffset());
  return now.toISOString().slice(0, 16);
}

function initialForm(): IncidentForm {
  return { title: "", severity: IncidentSeverity.Low, location: "", occurredAt: nowForDateTimeLocal(), description: "" };
}

export function IncidentsPage() {
  const { session } = useAuth();
  const { showSuccess } = useToast();
  const canReview = session
    ? ([EmployeeRole.SafetyOfficer, EmployeeRole.HR, EmployeeRole.Executive] as EmployeeRole[]).includes(session.role)
    : false;

  const [myReports, setMyReports] = useState<IncidentReportDto[]>([]);
  const [allReports, setAllReports] = useState<IncidentReportDto[]>([]);
  const [form, setForm] = useState(initialForm());
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  const load = useCallback(async () => {
    const requests: Promise<unknown>[] = [getMyIncidentReports().then(setMyReports)];
    if (canReview) {
      requests.push(getAllIncidentReports().then(setAllReports));
    }
    await Promise.all(requests);
  }, [canReview]);
  const page = useLoad(load);
  const { isBusy, act } = useAction(page.reload);

  async function handleSubmit() {
    setError(null);
    setIsSubmitting(true);
    try {
      await submitIncidentReport({
        title: form.title,
        description: form.description,
        severity: form.severity,
        location: form.location,
        occurredAtUtc: new Date(form.occurredAt).toISOString(),
      });
      setForm(initialForm());
      showSuccess("Your report was submitted.");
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
      title: "What happened",
      validate: () => (!form.title || !form.location || !form.occurredAt ? "Please fill in all fields." : null),
      content: (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm text-slate-700 sm:col-span-2">
            Title
            <input
              value={form.title}
              onChange={(e) => setForm((prev) => ({ ...prev, title: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Severity
            <select
              value={form.severity}
              onChange={(e) => setForm((prev) => ({ ...prev, severity: Number(e.target.value) as IncidentSeverity }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            >
              {Object.entries(IncidentSeverityLabels).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Location
            <input
              value={form.location}
              onChange={(e) => setForm((prev) => ({ ...prev, location: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            When did it happen?
            <input
              type="datetime-local"
              max={nowForDateTimeLocal()}
              value={form.occurredAt}
              onChange={(e) => setForm((prev) => ({ ...prev, occurredAt: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
        </div>
      ),
    },
    {
      title: "Description",
      validate: () => (!form.description ? "Please describe what happened." : null),
      content: (
        <label className="flex flex-col gap-1 text-sm text-slate-700">
          Description
          <textarea
            rows={4}
            value={form.description}
            onChange={(e) => setForm((prev) => ({ ...prev, description: e.target.value }))}
            className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
          />
        </label>
      ),
    },
  ];

  return (
    <LoadStatus state={page} className="stagger-children flex flex-col gap-6">
      {canReview && (
        <IncidentReviewQueue
          items={allReports}
          isBusy={isBusy}
          canManage={canReview}
          onAdvance={(id, status, reviewNotes) =>
            act(() => updateIncidentStatus(id, { status, reviewNotes: reviewNotes || undefined }))
          }
        />
      )}

      <div className="rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
        <h3 className="mb-4 text-sm font-semibold text-slate-900">Report an incident or near miss</h3>
        <StepForm
          steps={steps}
          onSubmit={handleSubmit}
          submitLabel="Submit report"
          submittingLabel="Submitting..."
          isSubmitting={isSubmitting}
          error={error}
        />
      </div>

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">My reports</h3>
        </div>
        {myReports.length === 0 ? (
          <EmptyNote>No incidents reported yet.</EmptyNote>
        ) : (
          <ul className="divide-y divide-slate-100">
            {myReports.map((report) => (
              <li key={report.id} className="px-6 py-4">
                <div className="flex flex-wrap items-center gap-2">
                  <p className="text-sm font-medium text-slate-900">{report.title}</p>
                  <IncidentSeverityBadge severity={report.severity} />
                  <IncidentStatusBadge status={report.status} />
                </div>
                <p className="mt-1 text-xs text-slate-500">
                  {report.location} · {formatDateTime(report.occurredAtUtc)}
                </p>
                <IncidentReviewHistory steps={report.reviewHistory} />
                <AttachmentsPanel entityType={AttachmentEntityType.IncidentReport} entityId={report.id} canUpload compact />
              </li>
            ))}
          </ul>
        )}
      </div>
    </LoadStatus>
  );
}
