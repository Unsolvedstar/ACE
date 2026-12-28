import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { apiClient } from "../api/client";
import { AttachmentEntityType } from "../types/attachment";
import { AttachmentsPanel } from "./AttachmentsPanel";
import { ToastProvider } from "./ToastProvider";

afterEach(() => vi.restoreAllMocks());

describe("AttachmentsPanel", () => {
  it("says that a file is too large instead of sending it", async () => {
    vi.spyOn(apiClient, "get").mockResolvedValue({ data: [] });
    const post = vi.spyOn(apiClient, "post").mockResolvedValue({ data: {} });
    render(
      <ToastProvider>
        <AttachmentsPanel entityType={AttachmentEntityType.IncidentReport} entityId="incident-1" canUpload />
      </ToastProvider>,
    );
    await screen.findByText("No files attached.");
    const choose = (name: string, size: number) =>
      userEvent.upload(screen.getByLabelText("Upload file"), new File([new Uint8Array(size)], name, { type: "application/pdf" }));

    await choose("scan.pdf", 10 * 1024 * 1024);
    expect(screen.getAllByText('"scan.pdf" is too large. Files can be up to 10 MB.')).not.toHaveLength(0);
    expect(post).not.toHaveBeenCalled();

    await choose("scan-small.pdf", 1024);
    expect(await screen.findByText('"scan-small.pdf" uploaded.')).toBeInTheDocument();
    expect(post).toHaveBeenCalledTimes(1);
  });
});
