import { apiClient, REFRESH_TOKEN_STORAGE_KEY } from "./client";
import type { ChangePasswordRequest, ProfileDto, SetSignatureRequest, SignatureDto } from "../types/account";

export async function getProfile(): Promise<ProfileDto> {
  const { data } = await apiClient.get<ProfileDto>("/account/profile");
  return data;
}

/** This ends the person's other sessions. The token tells the server which one is this one, so that it goes on. */
export async function changePassword(request: ChangePasswordRequest): Promise<void> {
  const refreshToken = localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY);
  await apiClient.post("/account/change-password", { ...request, refreshToken });
}

export async function getSignature(): Promise<SignatureDto> {
  const { data } = await apiClient.get<SignatureDto>("/account/signature");
  return data;
}

export async function setSignature(request: SetSignatureRequest): Promise<SignatureDto> {
  const { data } = await apiClient.put<SignatureDto>("/account/signature", request);
  return data;
}
