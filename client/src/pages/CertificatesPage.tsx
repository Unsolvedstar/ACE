import { useCallback, useRef, useState } from "react";
import { useAuth } from "../auth/AuthContext";
import { attachToSaved } from "../api/attachments";
import { extractErrorMessage } from "../api/client";
import { getAllCertificates, getMyCertificates, issueCertificate } from "../api/certificates";
import { AttachmentInput, type AttachmentInputHandle } from "../components/AttachmentInput";
import { AttachmentsPanel } from "../components/AttachmentsPanel";
import { CertificateStatusBadge } from "../components/CertificateStatusBadge";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { StepForm, type WizardStep } from "../components/StepForm";
import { useToast } from "../components/ToastProvider";
import { formatDate } from "../lib/format";
import { useLoad } from "../lib/useLoad";
import { AttachmentEntityType } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import type { CertificateDto } from "../types/certificate";
import { sanitizeEmployeeNumber } from "../utils/textInput";

const initialForm = {
  employeeNumber: "",
  title: "",
  issuedDate: "",
  expiryDate: "",
  notes: "",
};

export function CertificatesPage() {
  const { session } = useAuth();
  const { showSuccess } = useToast();
  const isHR = session?.role === EmployeeRole.HR;

  const [myCertificates, setMyCertificates] = useState<CertificateDto[]>([]);
  const [allCertificates, setAllCertificates] = useState<CertificateDto[]>([]);
  const [form, setForm] = useState(initialForm);
  const [attachmentFile, setAttachmentFile] = useState<File | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const fileInputRef = useRef<AttachmentInputHandle>(null);

  const load = useCallback(async () => {
    const requests: Promise<unknown>[] = [getMyCertificates().then(setMyCertificates)];
    if (isHR) requests.push(getAllCertificates().then(setAllCertificates));
    await Promise.all(requests);
  }, [isHR]);
  const page = useLoad(load);

  async function handleIssue() {
    setError(null);
    setIsSubmitting(true);
    try {
      const certificate = await issueCertificate({ ...form, notes: form.notes || undefined });
      const problem = await attachToSaved(
        "The certificate was issued",
        AttachmentEntityType.Certificate,
        certificate.id,
        attachmentFile,
      );
      setForm(initialForm);
      setAttachmentFile(null);
      fileInputRef.current?.clear();
      setError(problem);
      if (!problem) showSuccess("The certificate was issued.");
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
      title: "Certificate",
      validate: () => (!form.employeeNumber || !form.title ? "Please fill in all fields." : null),
      content: (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Employee number
            <input
              required
              value={form.employeeNumber}
              onChange={(e) => setForm((prev) => ({ ...prev, employeeNumber: sanitizeEmployeeNumber(e.target.value) }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Certificate title
            <input
              required
              value={form.title}
              onChange={(e) => setForm((prev) => ({ ...prev, title: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
        </div>
      ),
    },
    {
      title: "Dates & notes",
      validate: () => (!form.issuedDate || !form.expiryDate ? "Please fill in all fields." : null),
      content: (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Issued date
            <input
              type="date"
              required
              value={form.issuedDate}
              onChange={(e) => setForm((prev) => ({ ...prev, issuedDate: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700">
            Expiry date
            <input
              type="date"
              required
              value={form.expiryDate}
              onChange={(e) => setForm((prev) => ({ ...prev, expiryDate: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700 sm:col-span-2">
            Notes (optional)
            <input
              value={form.notes}
              onChange={(e) => setForm((prev) => ({ ...prev, notes: e.target.value }))}
              className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
            />
          </label>
          <label className="flex flex-col gap-1 text-sm text-slate-700 sm:col-span-2">
            Attachment (optional)
            <AttachmentInput ref={fileInputRef} file={attachmentFile} onSelect={setAttachmentFile} />
          </label>
        </div>
      ),
    },
  ];

  return (
    <LoadStatus state={page} className="stagger-children flex flex-col gap-6">
      {isHR && (
        <>
          <div className="rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
            <h3 className="mb-4 text-sm font-semibold text-slate-900">Issue a certificate</h3>
            <StepForm
              steps={steps}
              onSubmit={handleIssue}
              submitLabel="Issue certificate"
              submittingLabel="Issuing..."
              isSubmitting={isSubmitting}
              error={error}
            />
          </div>

          <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
            <div className="border-b border-slate-200 px-6 py-4">
              <h3 className="text-sm font-semibold text-slate-900">All certificates</h3>
            </div>
            {allCertificates.length === 0 ? (
              <EmptyNote>No certificates issued yet.</EmptyNote>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[40rem] text-left text-sm">
                  <thead>
                    <tr className="text-xs uppercase tracking-wide text-slate-500">
                      <th className="px-6 py-2 font-medium">Employee</th>
                      <th className="px-6 py-2 font-medium">Title</th>
                      <th className="px-6 py-2 font-medium">Expiry</th>
                      <th className="px-6 py-2 font-medium">Status</th>
                      <th className="px-6 py-2 font-medium">Issued by</th>
                      <th className="px-6 py-2 font-medium">Attachments</th>
                    </tr>
                  </thead>
                  <tbody>
                    {allCertificates.map((cert) => (
                      <tr key={cert.id} className="border-t border-slate-100">
                        <td className="px-6 py-2 text-slate-700">{cert.employeeName}</td>
                        <td className="px-6 py-2 text-slate-700">{cert.title}</td>
                        <td className="px-6 py-2 text-slate-700">{formatDate(cert.expiryDate)}</td>
                        <td className="px-6 py-2">
                          <CertificateStatusBadge status={cert.status} />
                        </td>
                        <td className="px-6 py-2 text-slate-500">{cert.issuedByName}</td>
                        <td className="px-6 py-2">
                          <AttachmentsPanel
                            entityType={AttachmentEntityType.Certificate}
                            entityId={cert.id}
                            canUpload
                            compact
                          />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      )}

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">My certificates</h3>
        </div>
        {myCertificates.length === 0 ? (
          <EmptyNote>No certificates on record yet.</EmptyNote>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[40rem] text-left text-sm">
              <thead>
                <tr className="text-xs uppercase tracking-wide text-slate-500">
                  <th className="px-6 py-2 font-medium">Title</th>
                  <th className="px-6 py-2 font-medium">Issued</th>
                  <th className="px-6 py-2 font-medium">Expiry</th>
                  <th className="px-6 py-2 font-medium">Status</th>
                  <th className="px-6 py-2 font-medium">Notes</th>
                  <th className="px-6 py-2 font-medium">Attachments</th>
                </tr>
              </thead>
              <tbody>
                {myCertificates.map((cert) => (
                  <tr key={cert.id} className="border-t border-slate-100">
                    <td className="px-6 py-2 text-slate-700">{cert.title}</td>
                    <td className="px-6 py-2 text-slate-700">{formatDate(cert.issuedDate)}</td>
                    <td className="px-6 py-2 text-slate-700">{formatDate(cert.expiryDate)}</td>
                    <td className="px-6 py-2">
                      <CertificateStatusBadge status={cert.status} />
                    </td>
                    <td className="px-6 py-2 text-slate-500">{cert.notes ?? "—"}</td>
                    <td className="px-6 py-2">
                      <AttachmentsPanel
                        entityType={AttachmentEntityType.Certificate}
                        entityId={cert.id}
                        canUpload={isHR}
                        compact
                      />
                    </td>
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
