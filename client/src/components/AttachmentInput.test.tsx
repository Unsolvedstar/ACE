import { createRef } from "react";
import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { AttachmentInput, type AttachmentInputHandle } from "./AttachmentInput";

const MB = 1024 * 1024;

function pdf(name: string, size: number) {
  return new File([new Uint8Array(size)], name, { type: "application/pdf" });
}

function renderInput() {
  const onSelect = vi.fn();
  const ref = createRef<AttachmentInputHandle>();
  render(
    <label>
      Attachment
      <AttachmentInput ref={ref} file={null} onSelect={onSelect} />
    </label>,
  );
  return { onSelect, clear: () => act(() => ref.current!.clear()), input: screen.getByLabelText<HTMLInputElement>("Attachment") };
}

describe("AttachmentInput", () => {
  it("refuses a file that is too large, and says so", async () => {
    const { onSelect, input } = renderInput();
    await userEvent.upload(input, pdf("roster.pdf", MB));
    expect(onSelect).toHaveBeenLastCalledWith(expect.objectContaining({ name: "roster.pdf" }));

    await userEvent.upload(input, pdf("scan.pdf", 10 * MB));

    expect(screen.getByText('"scan.pdf" is too large. Files can be up to 10 MB.')).toBeInTheDocument();
    expect(input.files).toHaveLength(0);
    expect(onSelect).toHaveBeenLastCalledWith(null);
  });

  it("drops the message when a smaller file is chosen", async () => {
    const { onSelect, input } = renderInput();
    await userEvent.upload(input, pdf("scan.pdf", 10 * MB));

    await userEvent.upload(input, pdf("scan-small.pdf", 9.9 * MB));

    expect(screen.queryByText(/too large/)).not.toBeInTheDocument();
    expect(input.files).toHaveLength(1);
    expect(onSelect).toHaveBeenLastCalledWith(expect.objectContaining({ name: "scan-small.pdf" }));
  });

  it("can be cleared once the form has been sent", async () => {
    const { clear, input } = renderInput();
    await userEvent.upload(input, pdf("roster.pdf", MB));
    clear();
    expect(input.files).toHaveLength(0);

    await userEvent.upload(input, pdf("scan.pdf", 10 * MB));
    clear();
    expect(screen.queryByText(/too large/)).not.toBeInTheDocument();
  });
});
