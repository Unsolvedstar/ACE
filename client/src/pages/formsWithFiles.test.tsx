import { fireEvent, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { noConnection, openPage } from "../test/pages";
import { EmployeeRole } from "../types/auth";
import { CertificatesPage } from "./CertificatesPage";
import { LeavePage } from "./LeavePage";
import { LegalAppointmentsPage } from "./LegalAppointmentsPage";
import { MedicalPage } from "./MedicalPage";
import { PoliciesPage } from "./PoliciesPage";
import { WorkShiftPage } from "./WorkShiftPage";

const { Employee, HR, Medical } = EmployeeRole;
const forms = [
  { title: "Apply for leave", page: <LeavePage />, role: Employee, send: "Submit request" },
  { title: "Issue a certificate", page: <CertificatesPage />, role: HR, send: "Issue certificate" },
  { title: "Record a medical examination", page: <MedicalPage />, role: Medical, send: "Record examination" },
  { title: "Request a legal appointment", page: <LegalAppointmentsPage />, role: Employee, send: "Submit request" },
  { title: "Publish a policy", page: <PoliciesPage />, role: HR, send: "Publish" },
  { title: "Post a schedule", page: <WorkShiftPage />, role: HR, send: "Post schedule" },
];

// Each form is saved first, and its file is uploaded after that.
describe.each(forms)('the form "$title"', ({ title, page, role, send }) => {
  let saved: string[];
  let upload: () => Promise<{ data: unknown }>;

  beforeEach(() => {
    saved = [];
    vi.spyOn(apiClient, "post").mockImplementation(async (url) => {
      if (url.startsWith("/attachments/")) return upload();
      saved.push(url);
      return { data: { id: "new" } };
    });
    openPage(page, role);
  });

  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });

  const section = () => screen.getByRole("heading", { name: title }).parentElement!;
  const form = () => within(section());
  const fields = () => [...section().querySelectorAll<HTMLInputElement>("input:not([type=file]), textarea")];
  const press = (name: string) => userEvent.click(form().getByRole("button", { name }));

  async function fillInAndSend() {
    const fillIn = () =>
      fields().forEach((field) => {
        fireEvent.change(field, { target: { value: field.type === "date" ? "2027-01-04" : "0820000000" } });
      });
    fillIn();
    if (form().queryByRole("button", { name: "Next" })) {
      await press("Next");
      fillIn();
    }
    await userEvent.upload(form().getByLabelText(/^Attachment/), new File(["%PDF"], "scan.pdf", { type: "application/pdf" }));
    await press(send);
  }

  it("isn't sent a second time because its file couldn't be uploaded", async () => {
    upload = () => Promise.reject(noConnection());
    await fillInAndSend();

    expect(await form().findByText(/but there was a problem with its file\. .*You can add the file below\./)).toBeInTheDocument();
    expect(saved).toHaveLength(1);

    // There is nothing left in it to send again.
    fields().forEach((field) => expect(field).toHaveValue(""));
    const next = form().queryByRole("button", { name: "Next" });
    await press(next ? "Next" : send);
    expect(saved).toHaveLength(1);
  });

  it("is empty again after it has been sent with its file", async () => {
    upload = () => Promise.resolve({ data: {} });
    await fillInAndSend();

    await vi.waitFor(() => fields().forEach((field) => expect(field).toHaveValue("")));
    expect(form().queryByText(/problem with its file/)).not.toBeInTheDocument();
    expect(saved).toHaveLength(1);
  });
});
