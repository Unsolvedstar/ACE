import axios, { AxiosError, type AxiosAdapter, type InternalAxiosRequestConfig } from "axios";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  apiClient,
  extractErrorMessage,
  readStoredSession,
  REFRESH_TOKEN_STORAGE_KEY,
  SESSION_CHANGED_EVENT,
  SESSION_EXPIRED_EVENT,
  SESSION_STORAGE_KEY,
  TOKEN_STORAGE_KEY,
} from "./client";

function accept(config: InternalAxiosRequestConfig, data: unknown) {
  return { data, status: 200, statusText: "OK", headers: {}, config };
}

function reject(config: InternalAxiosRequestConfig, status = 401): never {
  const response = { data: {}, status, statusText: "", headers: {}, config };
  throw new AxiosError(`Request failed with status code ${status}`, AxiosError.ERR_BAD_REQUEST, config, null, response);
}

const realAdapters = { shared: axios.defaults.adapter, client: apiClient.defaults.adapter };

function answerWith(handle: AxiosAdapter) {
  axios.defaults.adapter = handle;
  apiClient.defaults.adapter = handle;
}

afterEach(() => {
  localStorage.clear();
  axios.defaults.adapter = realAdapters.shared;
  apiClient.defaults.adapter = realAdapters.client;
});

// Stands in for the server: it only accepts the newest access token, and each refresh token once.
class FakeServer {
  validToken = "token-1";
  validRefreshToken = "refresh-1";
  sessionIsOver = false;
  renewalTrouble: "connection drops" | "no answer" | 408 | 429 | 503 | null = null;
  renewalTimeLimit: number | undefined;
  refreshes = 0;
  attempts = 0;
  received: { method?: string; url?: string; body: unknown }[] = [];

  handle: AxiosAdapter = async (config) => {
    // Gives requests made at the same moment time to overlap, as they do on a real network.
    await new Promise((resolve) => setTimeout(resolve, 5));

    if (config.url?.endsWith("/auth/refresh")) {
      this.refreshes++;
      this.renewalTimeLimit = config.timeout;
      if (this.renewalTrouble === "connection drops") {
        throw new AxiosError("Network Error", AxiosError.ERR_NETWORK, config);
      }
      if (this.renewalTrouble === "no answer") {
        const code = config.transitional?.clarifyTimeoutError ? AxiosError.ETIMEDOUT : AxiosError.ECONNABORTED;
        throw new AxiosError("timeout of 15000ms exceeded", code, config);
      }
      if (this.renewalTrouble) {
        return reject(config, this.renewalTrouble);
      }
      if (this.sessionIsOver || JSON.parse(config.data).refreshToken !== this.validRefreshToken) {
        return reject(config);
      }
      this.validToken = `token-${this.refreshes + 1}`;
      this.validRefreshToken = `refresh-${this.refreshes + 1}`;
      return accept(config, { accessToken: this.validToken, refreshToken: this.validRefreshToken });
    }

    this.attempts++;
    if (config.headers.Authorization !== `Bearer ${this.validToken}`) {
      return reject(config);
    }
    this.received.push({ method: config.method, url: config.url, body: config.data && JSON.parse(config.data) });
    return accept(config, { ok: config.url });
  };
}

describe("apiClient when the access token has expired", () => {
  let server: FakeServer;
  const onSessionExpired = vi.fn();

  beforeEach(() => {
    server = new FakeServer();
    answerWith(server.handle);
    localStorage.setItem(TOKEN_STORAGE_KEY, "expired");
    localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, "refresh-1");
    window.addEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
  });

  afterEach(() => {
    window.removeEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
    onSessionExpired.mockReset();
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

  it("counts a connection that drops during the renewal as being offline, not as the end of the session", async () => {
    server.renewalTrouble = "connection drops";

    const error = await apiClient.post("/incidents", { title: "Fall of ground" }).catch((reason: unknown) => reason);

    // No response is what tells callers that they are offline.
    expect(error).toMatchObject({ code: AxiosError.ERR_NETWORK });
    expect(error).not.toHaveProperty("response");
    expect(onSessionExpired).not.toHaveBeenCalled();
    expect(localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY)).toBe("refresh-1");

    server.renewalTrouble = null;
    await apiClient.post("/incidents", { title: "Fall of ground" });
    expect(server.received).toHaveLength(1);
  });

  // The server had already refused what was sent, so unlike in other cases, it can't have been saved.
  it.each([
    ["connection drops", "The server can't be reached. Please check your connection and try again."],
    ["no answer", "The server is taking too long to answer. Please check your connection and try again."],
  ] as const)("says what is wrong if the session can't be renewed: %s", async (trouble, message) => {
    server.renewalTrouble = trouble;

    const error = await apiClient.post("/incidents", {}).catch((reason: unknown) => reason);

    expect(extractErrorMessage(error)).toBe(message);
  });

  it.each([408, 429, 503] as const)("doesn't end the session when the server is too busy to renew it (%s)", async (status) => {
    server.renewalTrouble = status;

    await expect(apiClient.get("/policies")).rejects.toMatchObject({ response: { status } });

    expect(onSessionExpired).not.toHaveBeenCalled();
  });

  it("doesn't wait forever for a renewal that gets no answer", async () => {
    await apiClient.get("/policies");

    expect(server.renewalTimeLimit).toBeGreaterThan(0);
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

// Stands in for the server when two people use the same computer. Like the real one, it goes by the access
// token to tell who sent something.
class SharedComputer {
  owners = new Map([
    ["Thabo's token", "Thabo"],
    ["Lerato's token", "Lerato"],
  ]);
  received: string[] = [];
  role: string = "Employee";
  refusesToRenew = false;
  // What happens on the computer while the answer to a request is on its way.
  meanwhile: Record<string, () => void> = {};

  handle: AxiosAdapter = async (config) => {
    await new Promise((resolve) => setTimeout(resolve, 5));
    const url = config.url!.replace(/^\/api/, "");
    const owner = this.owners.get(String(config.headers.Authorization).replace("Bearer ", ""));
    this.meanwhile[url]?.();

    if (url === "/auth/refresh") {
      if (this.refusesToRenew) return reject(config);
      const name = JSON.parse(config.data).refreshToken.replace("'s refresh token", "");
      this.owners.set(`${name}'s new token`, name);
      return accept(config, {
        accessToken: `${name}'s new token`,
        refreshToken: `${name}'s new refresh token`,
        fullName: name,
        role: this.role,
        expiresAtUtc: "2027-01-04T10:00:00Z",
      });
    }
    if (url === "/auth/login") return accept(config, {});
    if (!owner) return reject(config);
    this.received.push(`${url} from ${owner}`);
    return accept(config, { ok: url });
  };
}

function signIn(name: string, accessToken = `${name}'s token`) {
  localStorage.setItem(TOKEN_STORAGE_KEY, accessToken);
  localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, `${name}'s refresh token`);
  const session = { employeeId: `${name}'s id`, fullName: name, role: "Employee", expiresAtUtc: "2027-01-04T09:00:00Z" };
  localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(session));
}

describe("apiClient when an answer arrives after the person who asked has signed out", () => {
  let computer: SharedComputer;
  const onSessionExpired = vi.fn();

  beforeEach(() => {
    computer = new SharedComputer();
    answerWith(computer.handle);
    window.addEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
  });

  afterEach(() => {
    window.removeEventListener(SESSION_EXPIRED_EVENT, onSessionExpired);
    onSessionExpired.mockReset();
  });

  it("doesn't put their renewed tokens in the place of the next person's", async () => {
    signIn("Thabo", "expired");
    computer.meanwhile["/auth/refresh"] = () => signIn("Lerato");

    await expect(apiClient.post("/incidents", {})).rejects.toThrow("Signed out");
    await apiClient.post("/leave", {});

    expect(computer.received).toEqual(["/leave from Lerato"]);
    expect(localStorage.getItem(REFRESH_TOKEN_STORAGE_KEY)).toBe("Lerato's refresh token");
  });

  it("doesn't leave their renewed tokens on the computer if nobody else has signed in", async () => {
    signIn("Thabo", "expired");
    computer.meanwhile["/auth/refresh"] = () => localStorage.clear();

    await expect(apiClient.get("/policies")).rejects.toThrow("Signed out");

    expect(localStorage).toHaveLength(0);
  });

  it.each([
    ["with a token that had expired", () => signIn("Thabo", "expired")],
    ["just after they signed out", () => {}],
  ])("doesn't send something again in the next person's name if it was sent %s", async (_, before) => {
    before();
    computer.meanwhile["/incidents"] = () => signIn("Lerato");

    await expect(apiClient.post("/incidents", {})).rejects.toThrow("Signed out");

    expect(computer.received).toEqual([]);
  });

  it("doesn't sign the next person out if their session couldn't be renewed", async () => {
    signIn("Thabo", "expired");
    computer.refusesToRenew = true;
    computer.meanwhile["/auth/refresh"] = () => signIn("Lerato");

    await expect(apiClient.get("/policies")).rejects.toThrow("Signed out");

    expect(onSessionExpired).not.toHaveBeenCalled();
  });

  it("doesn't do the second half of what they were saving in the next person's name", async () => {
    signIn("Thabo");
    computer.meanwhile["/policies"] = () => signIn("Lerato");
    async function publishWithFile() {
      await apiClient.post("/policies", {});
      await apiClient.post("/attachments", {});
    }

    await expect(publishWithFile()).rejects.toThrow("Signed out");

    expect(computer.received).toEqual(["/policies from Thabo"]);
  });

  it("still says that something was saved if nobody else has signed in", async () => {
    signIn("Thabo");
    computer.meanwhile["/incidents"] = () => localStorage.clear();

    await expect(apiClient.post("/incidents", {})).resolves.toMatchObject({ status: 200 });
  });

  it("doesn't stop someone from signing in because another tab was faster", async () => {
    computer.meanwhile["/auth/login"] = () => signIn("Lerato");

    await expect(apiClient.post("/auth/login", {})).resolves.toMatchObject({ status: 200 });
  });

  it("doesn't mistake a renewal in another tab for someone else signing in", async () => {
    signIn("Thabo", "expired");
    computer.meanwhile["/auth/refresh"] = () => localStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, "from the other tab");

    await apiClient.post("/incidents", {});

    expect(computer.received).toEqual(["/incidents from Thabo"]);
  });

  it("knows the role that they have been given since they signed in", async () => {
    const onChange = vi.fn();
    window.addEventListener(SESSION_CHANGED_EVENT, onChange, { once: true });
    signIn("Thabo", "expired");
    computer.role = "LineManager";

    await apiClient.get("/leave/mine");

    expect(readStoredSession()).toMatchObject({ fullName: "Thabo", role: "LineManager" });
    expect(onChange).toHaveBeenCalledTimes(1);
    // Still the same sign-in, so what they were doing goes on.
    expect(computer.received).toEqual(["/leave/mine from Thabo"]);
  });
});

describe("how long apiClient waits for an answer", () => {
  let limits: (number | undefined)[];

  beforeEach(() => {
    limits = [];
    answerWith(async (config) => {
      limits.push(config.timeout);
      return accept(config, {});
    });
  });

  it("gives loading half a minute, saving a minute, and files five", async () => {
    await apiClient.get("/leave/mine");
    await apiClient.post("/leave", { reason: "Family" });
    await apiClient.delete("/workflows/1");
    await apiClient.post("/attachments/1/2", new FormData());
    await apiClient.get("/attachments/1/download", { responseType: "blob" });

    expect(limits).toEqual([30_000, 60_000, 60_000, 300_000, 300_000]);
  });

  it("leaves a request its own limit", async () => {
    await apiClient.get("/notifications/unread-count", { timeout: 15_000 });

    expect(limits).toEqual([15_000]);
  });
});

describe("extractErrorMessage", () => {
  // Makes a real request, so that the message goes through everything that a page's own requests do.
  async function messageFor(send: () => Promise<unknown>, adapter: AxiosAdapter): Promise<string> {
    answerWith(adapter);
    return extractErrorMessage(await send().catch((error: unknown) => error));
  }

  function answer(status: number, data: unknown): AxiosAdapter {
    return async (config) => {
      const response = { data, status, statusText: "", headers: {}, config };
      throw new AxiosError(`Request failed with status code ${status}`, undefined, config, null, response);
    };
  }

  function noAnswer(code: string): AxiosAdapter {
    return async (config) => {
      throw new AxiosError("timeout of 30000ms exceeded", code, config);
    };
  }

  const load = () => apiClient.get("/leave/mine");
  const save = () => apiClient.post("/leave", {});

  it("passes on what the server says", async () => {
    expect(await messageFor(save, answer(400, { error: "End date is before the start date." }))).toBe(
      "End date is before the start date.",
    );
    expect(await messageFor(save, answer(400, { errors: { Reason: ["A reason is required."] } }))).toBe(
      "A reason is required.",
    );
  });

  it("also passes that on when it asked for a file", async () => {
    const reason = new Blob([JSON.stringify({ error: "This leave request isn't approved yet." })], {
      type: "application/json",
    });

    const download = () => apiClient.get("/leave/1/signed-document", { responseType: "blob" });

    expect(await messageFor(download, answer(400, reason))).toBe("This leave request isn't approved yet.");
  });

  it("says in plain words that there was no answer", async () => {
    expect(await messageFor(load, noAnswer(AxiosError.ETIMEDOUT))).toBe(
      "The server is taking too long to answer. Please check your connection and try again.",
    );
    expect(await messageFor(load, noAnswer(AxiosError.ERR_NETWORK))).toBe(
      "The server can't be reached. Please check your connection and try again.",
    );
  });

  it("warns that something may have been saved without an answer, but not when signing in", async () => {
    expect(await messageFor(save, noAnswer(AxiosError.ETIMEDOUT))).toContain("may have been saved");
    expect(await messageFor(save, noAnswer(AxiosError.ERR_NETWORK))).toContain("may have been saved");
    expect(await messageFor(() => apiClient.post("/auth/login", {}), noAnswer(AxiosError.ERR_NETWORK))).toBe(
      "The server can't be reached. Please check your connection and try again.",
    );
  });

  it.each([
    [403, "You don't have permission to do that."],
    [429, "That was too many attempts. Please wait a minute and try again."],
    [500, "Something went wrong on the server. Please try again in a minute."],
    [418, "Something went wrong. Please try again."],
  ])("explains a bare status %s", async (status, message) => {
    expect(await messageFor(load, answer(status, ""))).toBe(message);
  });
});
