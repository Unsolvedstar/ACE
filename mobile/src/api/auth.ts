import { apiClient } from "./client";
import type { AuthResponse, LoginRequest } from "../types/auth";

export async function login(request: LoginRequest): Promise<AuthResponse> {
  const { data } = await apiClient.post<AuthResponse>("/auth/login", request);
  return data;
}

// Nobody waits for the answer (see signOut), but a phone only sends a few requests to a server at a time,
// and this one mustn't hold up the next person's. A minute still lets a sleeping server wake up.
const LOGOUT_TIMEOUT_MS = 60_000;

export async function logout(refreshToken: string): Promise<void> {
  await apiClient.post("/auth/logout", { refreshToken }, { timeout: LOGOUT_TIMEOUT_MS });
}
