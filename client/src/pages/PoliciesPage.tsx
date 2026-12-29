import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { useAuth } from "../auth/AuthContext";
import { getSignature } from "../api/account";
import { extractErrorMessage } from "../api/client";
import {
  acknowledgePolicy,
  createPolicy,
  downloadSignedPolicyAttachment,
  getPolicies,
  getPolicyAcknowledgments,
  POLICY_ACKNOWLEDGED_EVENT,
} from "../api/policies";
import { attachToSaved, getAttachmentsForEntity } from "../api/attachments";
import { AttachmentInput, type AttachmentInputHandle } from "../components/AttachmentInput";
import { AttachmentsPanel } from "../components/AttachmentsPanel";
import { Badge } from "../components/Badge";
import { EmptyNote, LoadStatus } from "../components/LoadStatus";
import { SignaturePad, type SignaturePadHandle } from "../components/SignaturePad";
import { useToast } from "../components/ToastProvider";
import { formatDateTime } from "../lib/format";
import { useLoad } from "../lib/useLoad";
import { AttachmentEntityType, type AttachmentDto } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import type { PolicyAcknowledgmentDto, PolicyDto } from "../types/policy";

export function PoliciesPage() {
  const { session } = useAuth();
  const { showSuccess, showError } = useToast();
  const isHR = session?.role === EmployeeRole.HR;

  const [policies, setPolicies] = useState<PolicyDto[]>([]);
  const [title, setTitle] = useState("");
  const [content, setContent] = useState("");
  const [attachmentFile, setAttachmentFile] = useState<File | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const fileInputRef = useRef<AttachmentInputHandle>(null);
  const [isActing, setIsActing] = useState(false);
  const [openRosterId, setOpenRosterId] = useState<string | null>(null);
  const [roster, setRoster] = useState<PolicyAcknowledgmentDto[]>([]);
  const [rosterAttachments, setRosterAttachments] = useState<AttachmentDto[]>([]);
  const [hasSavedSignature, setHasSavedSignature] = useState(true);
  const [signingId, setSigningId] = useState<string | null>(null);
  const [signError, setSignError] = useState<string | null>(null);
  const signaturePadRef = useRef<SignaturePadHandle>(null);

  const load = useCallback(() => getPolicies().then(setPolicies), []);
  const page = useLoad(load);
  const { reload } = page;

  useEffect(() => {
    window.addEventListener(POLICY_ACKNOWLEDGED_EVENT, reload);
    return () => window.removeEventListener(POLICY_ACKNOWLEDGED_EVENT, reload);
  }, [reload]);

  useEffect(() => {
    getSignature()
      .then((signature) => setHasSavedSignature(signature.hasSignature))
      .catch(() => {
        // Assume a signature exists so the inline pad doesn't flash in unnecessarily.
      });
  }, []);

  async function handlePublish(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setIsSubmitting(true);
    try {
      const policy = await createPolicy({ title, content });
      const problem = await attachToSaved(
        "The policy was published",
        AttachmentEntityType.Policy,
        policy.id,
        attachmentFile,
      );
      setTitle("");
      setContent("");
      setAttachmentFile(null);
      fileInputRef.current?.clear();
      setError(problem);
      if (!problem) showSuccess("The policy was published.");
      await reload();
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setIsSubmitting(false);
    }
  }

  function handleAcknowledgeClick(id: string) {
    if (!hasSavedSignature) {
      setSignError(null);
      setSigningId(id);
      return;
    }
    void acknowledge(id);
  }

  async function acknowledge(id: string, signaturePngBase64?: string) {
    setIsActing(true);
    try {
      await acknowledgePolicy(id, { signaturePngBase64 });
      setHasSavedSignature(true);
      setSigningId(null);
      await reload();
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setIsActing(false);
    }
  }

  function confirmSign(id: string) {
    const drawn = signaturePadRef.current?.getSignature();
    if (!drawn) {
      setSignError("Please sign to acknowledge this policy.");
      return;
    }
    setSignError(null);
    void acknowledge(id, drawn);
  }

  async function toggleRoster(id: string) {
    if (openRosterId === id) {
      setOpenRosterId(null);
      return;
    }
    setIsActing(true);
    try {
      const [ackData, attachments] = await Promise.all([
        getPolicyAcknowledgments(id),
        getAttachmentsForEntity(AttachmentEntityType.Policy, id),
      ]);
      setRoster(ackData);
      setRosterAttachments(attachments);
      setOpenRosterId(id);
    } catch (err) {
      showError(extractErrorMessage(err));
    } finally {
      setIsActing(false);
    }
  }

  async function handleDownloadSigned(policyId: string, employeeId: string, employeeName: string, attachment: AttachmentDto) {
    try {
      await downloadSignedPolicyAttachment(
        policyId, employeeId, attachment.id, `${attachment.fileName.replace(/\.\w+$/, "")}-signed-${employeeName}.pdf`,
      );
    } catch (err) {
      showError(extractErrorMessage(err));
    }
  }

  return (
    <LoadStatus state={page} className="stagger-children flex flex-col gap-6">
      {isHR && (
        <div className="rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
          <h3 className="mb-4 text-sm font-semibold text-slate-900">Publish a policy</h3>
          <form onSubmit={handlePublish} className="flex flex-col gap-3">
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Title
              <input
                required
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Content
              <textarea
                required
                value={content}
                onChange={(e) => setContent(e.target.value)}
                rows={4}
                className="rounded-md border border-slate-300 px-3 py-2 text-sm focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
              />
            </label>
            <label className="flex flex-col gap-1 text-sm text-slate-700">
              Attachment (optional)
              <AttachmentInput ref={fileInputRef} file={attachmentFile} onSelect={setAttachmentFile} />
            </label>
            {error && <p className="text-sm text-red-600">{error}</p>}
            <button
              type="submit"
              disabled={isSubmitting}
              className="mt-1 w-fit rounded-md bg-gold-600 px-4 py-2 text-sm font-medium text-white hover:bg-gold-500 disabled:opacity-50"
            >
              {isSubmitting ? "Publishing..." : "Publish"}
            </button>
          </form>
        </div>
      )}

      <div className="rounded-lg border border-slate-200 bg-white shadow-sm">
        <div className="border-b border-slate-200 px-6 py-4">
          <h3 className="text-sm font-semibold text-slate-900">Policies & documents</h3>
        </div>
        {policies.length === 0 ? (
          <EmptyNote>No policies published yet.</EmptyNote>
        ) : (
          <ul className="divide-y divide-slate-100">
            {policies.map((policy) => (
              <li key={policy.id} className="px-6 py-4">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div className="max-w-2xl">
                    <p className="text-sm font-medium text-slate-900">{policy.title}</p>
                    <p className="text-xs text-slate-500">
                      Published by {policy.publishedByName} — {formatDateTime(policy.publishedAtUtc)}
                    </p>
                    <p className="mt-2 whitespace-pre-wrap text-sm text-slate-600">{policy.content}</p>
                  </div>
                  <div className="flex flex-col items-end gap-2">
                    {policy.acknowledgedByMe ? (
                      <Badge label={`Acknowledged ${formatDateTime(policy.acknowledgedAtUtc!)}`} tone="emerald" />
                    ) : (
                      <button
                        type="button"
                        disabled={isActing}
                        onClick={() => handleAcknowledgeClick(policy.id)}
                        className="rounded-md bg-gold-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-gold-500 disabled:opacity-50"
                      >
                        Acknowledge
                      </button>
                    )}
                    {isHR && (
                      <button
                        type="button"
                        onClick={() => toggleRoster(policy.id)}
                        className="text-xs text-slate-500 hover:underline"
                      >
                        {policy.acknowledgmentCount} acknowledged — view roster
                      </button>
                    )}
                  </div>
                </div>

                {signingId === policy.id && (
                  <div className="mt-3 max-w-sm rounded-md border border-slate-200 bg-slate-50 p-3">
                    <p className="mb-1 text-xs font-medium text-slate-700">Sign to acknowledge</p>
                    <SignaturePad ref={signaturePadRef} height={110} />
                    {signError && <p className="mt-1 text-xs text-red-600">{signError}</p>}
                    <div className="mt-2 flex gap-2">
                      <button
                        type="button"
                        disabled={isActing}
                        onClick={() => confirmSign(policy.id)}
                        className="rounded-md bg-gold-600 px-3 py-1 text-xs font-medium text-white hover:bg-gold-500 disabled:opacity-50"
                      >
                        Confirm & acknowledge
                      </button>
                      <button
                        type="button"
                        onClick={() => setSigningId(null)}
                        className="text-xs text-slate-500 hover:underline"
                      >
                        Cancel
                      </button>
                    </div>
                  </div>
                )}

                {isHR && openRosterId === policy.id && (
                  <div className="mt-3 rounded-md bg-slate-50 p-3">
                    {roster.length === 0 ? (
                      <p className="text-xs text-slate-500">No one has acknowledged this yet.</p>
                    ) : (
                      <ul className="flex flex-col gap-2">
                        {roster.map((entry) => (
                          <li key={entry.employeeId} className="text-xs text-slate-600">
                            <span>
                              {entry.employeeName} — {formatDateTime(entry.acknowledgedAtUtc)}
                            </span>
                            {rosterAttachments.length > 0 && (
                              <span className="ml-2 inline-flex flex-wrap gap-2">
                                {rosterAttachments.map((attachment) => (
                                  <button
                                    key={attachment.id}
                                    type="button"
                                    onClick={() => handleDownloadSigned(policy.id, entry.employeeId, entry.employeeName, attachment)}
                                    className="font-medium text-gold-700 hover:underline"
                                  >
                                    Download signed: {attachment.fileName}
                                  </button>
                                ))}
                              </span>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                )}

                <AttachmentsPanel entityType={AttachmentEntityType.Policy} entityId={policy.id} canUpload={isHR} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </LoadStatus>
  );
}
