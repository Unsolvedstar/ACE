import { screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { openPage } from "../test/pages";
import { AttachmentEntityType } from "../types/attachment";
import { EmployeeRole } from "../types/auth";
import { PolicyAcknowledgmentPopup } from "./PolicyAcknowledgmentPopup";

afterEach(() => {
  localStorage.clear();
  vi.restoreAllMocks();
});

describe("PolicyAcknowledgmentPopup", () => {
  it("shows the files of a policy, because people sign those as well", async () => {
    const policy = {
      id: "policy-1",
      title: "Blasting procedure",
      content: "See the document.",
      publishedByName: "Naledi HR",
      publishedAtUtc: "2026-12-01T08:00:00Z",
      acknowledgedByMe: false,
    };
    const file = { id: "file-1", fileName: "procedure.pdf", sizeBytes: 1024, uploadedByName: "Naledi HR" };
    openPage(<PolicyAcknowledgmentPopup />, EmployeeRole.Employee, {
      "/policies": [policy],
      "/account/signature": { hasSignature: true },
      [`/attachments/${AttachmentEntityType.Policy}/policy-1`]: [{ ...file, uploadedAtUtc: "2026-12-01T08:00:00Z" }],
    });

    expect(await screen.findByText("Blasting procedure")).toBeInTheDocument();
    expect(await screen.findByText("procedure.pdf")).toBeInTheDocument();
  });
});
