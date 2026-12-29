// Without this, Excel takes the file for an older kind and turns the "é" in a name into something else.
const BYTE_ORDER_MARK = "\uFEFF";

function escapeCsvValue(value: unknown): string {
  let stringValue = value === null || value === undefined ? "" : String(value);
  // A spreadsheet would run a text like this as a formula, and people choose their own names.
  if (typeof value === "string" && /^[=+\-@\t\r]/.test(value)) stringValue = `'${value}`;
  if (/[",\r\n]/.test(stringValue)) {
    return `"${stringValue.replace(/"/g, '""')}"`;
  }
  return stringValue;
}

export function downloadCsv(filename: string, headers: string[], rows: unknown[][]): void {
  const lines = [headers, ...rows].map((row) => row.map(escapeCsvValue).join(","));
  const csvContent = lines.join("\r\n");

  const blob = new Blob([BYTE_ORDER_MARK + csvContent], { type: "text/csv;charset=utf-8;" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
