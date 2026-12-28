import axios, { AxiosError, type AxiosAdapter, type InternalAxiosRequestConfig } from "axios";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiClient, REFRESH_TOKEN_STORAGE_KEY, SESSION_EXPIRED_EVENT, TOKEN_STORAGE_KEY } from "./client";

// Stands in for the server: it only accepts the newest access token, and each refresh token once.
class FakeServer {
  validToken = "token-1";
  validRefreshToken = "refresh-1";
  sessionIsOver = false;
  refreshes = 0;
  attempts = 0;
  received: { method?: string; url?: string; body: unknown }[] = [];

  handle: AxiosAdapter = async (config) => {
    // Gives requests made at the same moment time to overlap, as they do on a real network.
    await new Promise((resolve) => setTimeout(resolve, 5));

    if (config.url?.endsWith("/auth/refresh")) {
      this.refreshes++;
      if (this.sessionIsOver || JSON.parse(config.data).refreshToken !== this.validRefreshToken) {
        return this.reject(config);
      }
      this.validToken = `token-${this.refreshes + 1}`;
      this.validRefreshToken = `refresh-${this.refreshes + 1}`;
      return this.accept(config, { accessToken: this.validToken, refreshToken: this.validRefreshToken });
    }

    this.attempts++;
    if (config.headers.Authorization !== `Bearer ${this.validToken}`) {
      return this.reject(config);
    }
    this.received.push({ method: config.method, url: config.url, body: config.data && JSON.parse(config.data) });
    return this.accept(config, { ok: config.url });
  };

  private accept(config: InternalAxiosRequestConfig, data: unknown) {
    return { data, status: 200, statusText: "OK", headers: {}, config };
  }

  private reject(config: InternalAxiosRequestConfig): never {
    const response = { data: {}, status: 401, statusText: "Unauthorized", headers: {}, config };
    throw new AxiosError("Request failed with status code 401", AxiosError.ERR_BAD_REQUEST, config, null, response);
  }
}

describe("apiClient when the access token has expired", () => {
  let server: FakeServer;
  const onSessionExpired = vi.fn();
  const realAdapters = { shared: axios.defaults.adapter, client: apiClient.defaults.adapter };

  beforeEach(() => {
    server = new FakeServer();
    axios.defaults.adapter = server.handle;
    apiClient.defaults.adapter = server.handle;
    localStorage.setItem(TOKEN_STORAGE_KEY, "expired");
    localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, "refresh-1");
    window.addEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
  });

  afterEach(() => {
    window.removeEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
    onSessionExpired.mockReset();
    localStorage.clear();
    axios.defaults.adapter = realAdapters.shared;
    apiClient.defaults.adapter = realAdapters.client;
  });

  it("sends the form that ran into it again, once, with everything that was in it", async () => {
    const report = { title: "Fall of ground", location: "Section 4" };

    const response = await apiClient.post("/incidents", report);

    expect(response.data).toEqual({ ok: "/incidents" });
    expect(server.received).toEqual([{ method: "post", url: "/incidents", body: report }]);
    expect(localStorage.getItem(TOKEN_STORAGE_KEY)).toBe("token-2");
    expect(localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY)).toBe("refresh-2");
    expect(onSessionExpired).not.toHaveBeenCalled();
  });

  it("renews once for requests made at the same time, and finishes all of them", async () => {
    const urls = ["/policies", "/incidents", "/notifications"];

    const responses = await Promise.all(urls.map((url) => apiClient.get(url)));

    expect(responses.map((r) => r.data.ok)).toEqual(urls);
    expect(server.refreshes).toBe(1);
  });

  it("can renew again the next time the token expires", async () => {
    await apiClient.get("/policies");
    server.validToken = "expired in the meantime";

    await apiClient.get("/incidents");

    expect(server.refreshes).toBe(2);
    expect(server.received.map((r) => r.url)).toEqual(["/policies", "/incidents"]);
  });

  it("fails every waiting request and ends the session once if it can't be renewed", async () => {
    server.sessionIsOver = true;

    const results = await Promise.allSettled([apiClient.post("/incidents", {}), apiClient.get("/policies")]);

    expect(results.map((r) => r.status)).toEqual(["rejected", "rejected"]);
    expect(server.attempts).toBe(2); // Once each: there is no point in sending them again.
    expect(server.refreshes).toBe(1);
    expect(onSessionExpired).toHaveBeenCalledTimes(1);
  });

  it("ends the session without asking the server if there is nothing to renew it with", async () => {
    localStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY);

    await expect(apiClient.get("/policies")).rejects.toMatchObject({ response: { status: 401 } });

    expect(server.refreshes).toBe(0);
    expect(onSessionExpired).toHaveBeenCalledTimes(1);
  });

  it("gives up instead of going round in circles if the renewed token is refused too", async () => {
    const accept = server.handle;
    apiClient.defaults.adapter = (config) => {
      server.validToken = "something else";
      return accept(config);
    };

    await expect(apiClient.get("/policies")).rejects.toMatchObject({ response: { status: 401 } });

    expect(server.refreshes).toBe(1);
  });
});
