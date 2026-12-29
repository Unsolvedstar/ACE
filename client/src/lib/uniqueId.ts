/** Like crypto.randomUUID(), which browsers only offer on pages that were loaded over https. */
export function uniqueId(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) => byte.toString(16).padStart(2, "0")).join("");
}
