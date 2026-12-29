import { useEffect, useImperativeHandle, useRef, useState, type ChangeEvent, type Ref } from "react";
import { getFileSizeError } from "../api/attachments";

export interface AttachmentInputHandle {
  clear: () => void;
}

interface AttachmentInputProps {
  ref: Ref<AttachmentInputHandle>;
  file: File | null;
  /** Gets null if there is no file, or if it's too large to upload. */
  onSelect: (file: File | null) => void;
}

/** The file field of a form. The form is saved first and its file uploaded after that, so a file that is too
 * large has to be refused here, before anything is saved. */
export function AttachmentInput({ ref, file, onSelect }: AttachmentInputProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const [error, setError] = useState<string | null>(null);

  // Going back a step in a form takes this field away. The new one would look empty with a file still attached.
  const fileFromBefore = useRef(file);
  useEffect(() => {
    if (!fileFromBefore.current || !inputRef.current) return;
    const transfer = new DataTransfer();
    transfer.items.add(fileFromBefore.current);
    inputRef.current.files = transfer.files;
  }, []);

  useImperativeHandle(ref, () => ({
    clear: () => {
      if (inputRef.current) inputRef.current.value = "";
      setError(null);
    },
  }));

  function handleChange(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0] ?? null;
    const sizeError = file && getFileSizeError(file);
    if (sizeError) event.target.value = "";
    setError(sizeError);
    onSelect(sizeError ? null : file);
  }

  return (
    <>
      <input
        ref={inputRef}
        type="file"
        accept="application/pdf,image/jpeg,image/png"
        onChange={handleChange}
        className="rounded-md border border-slate-300 px-3 py-1.5 text-sm file:mr-2 file:rounded file:border-0 file:bg-slate-100 file:px-2 file:py-1 file:text-xs file:font-medium file:text-slate-700 focus:border-gold-500 focus:outline-none focus:ring-2 focus:ring-gold-500/15"
      />
      {error && <span className="text-xs text-red-600">{error}</span>}
    </>
  );
}
