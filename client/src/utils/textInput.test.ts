import { describe, expect, it } from "vitest";
import { sanitizeLettersOnly } from "./textInput";

describe("sanitizeLettersOnly", () => {
  it.each(["Zoë", "André Müller", "Mary-Anne O'Neil", "Nqobilé", "Łukasz"])("leaves the name %s as it is", (name) => {
    expect(sanitizeLettersOnly(name)).toBe(name);
  });

  it("takes out what isn't part of a name, and straightens an apostrophe", () => {
    expect(sanitizeLettersOnly("Th4bo!")).toBe("Thbo");
    expect(sanitizeLettersOnly("O’Neil")).toBe("O'Neil");
  });
});
