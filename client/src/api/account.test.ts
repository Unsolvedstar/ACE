import { afterEach, expect, it, vi } from "vitest";
import { changePassword } from "./account";
import { apiClient, REFRESH_TOKEN_STORAGE_KEY } from "./client";

afterEach(() => {
  vi.restoreAllMocks();
  localStorage.clear();
});

it("tells the server which session goes on after the password has changed", async () => {
  localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, "this-session");
  const post = vi.spyOn(apiClient, "post").mockResolvedValue({ data: {} });

  await changePassword({ currentPassword: "Old!2026x", newPassword: "New!2026x" });

  expect(post).toHaveBeenCalledWith("/account/change-password", {
    currentPassword: "Old!2026x",
    newPassword: "New!2026x",
    refreshToken: "this-session",
  });
});
