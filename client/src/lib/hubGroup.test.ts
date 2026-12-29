import { renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TOKEN_STORAGE_KEY, apiClient } from "../api/client";
import { useBoardHub } from "./useBoardHub";
import { useWorkflowRunHub } from "./useWorkflowRunHub";

// Stands in for the server. Like the real one, it only accepts a valid access token, and once a connection is gone
// it no longer knows what that one had joined.
const server = vi.hoisted(() => {
  type Connection = { joined: string | null; receive: (update: string) => void; lose: () => void };
  return {
    isUp: true,
    isSilent: false,
    joinError: null as string | null,
    validToken: "token-1",
    attempts: 0,
    connections: new Set<Connection>(),
    unanswered: new Set<string>(),
    // Without an answer, it's up to the caller to stop waiting for one. Until then, everyone else who asks for the
    // same address has to wait as well, as in a browser.
    async answer(address: string, timeout?: number) {
      if (this.isSilent || this.unanswered.has(address)) {
        if (!timeout) this.unanswered.add(address);
        await new Promise((_, reject) => timeout && setTimeout(() => reject(new Error("Timeout")), timeout));
      }
      if (!this.isUp) throw new Error("Failed to fetch");
    },
    send(group: string, update: string) {
      this.connections.forEach((connection) => connection.joined === group && connection.receive(update));
    },
    loseConnections() {
      this.connections.forEach((connection) => connection.lose());
    },
  };
});

vi.mock("@microsoft/signalr", () => {
  type Options = { accessTokenFactory: () => string };
  class HubConnection {
    joined: string | null = null;
    private isConnected = false;
    private handlers = new Map<string, () => void>();
    private closed = () => {};
    constructor(private url: string, private options: Options) {}
    on(update: string, handler: () => void) {
      this.handlers.set(update, handler);
    }
    onclose(callback: () => void) {
      this.closed = callback;
    }
    receive(update: string) {
      this.handlers.get(update)?.();
    }
    async start() {
      if (this.isConnected) throw new Error("Cannot start a HubConnection that is not in the 'Disconnected' state.");
      server.attempts++;
      await server.answer(this.url);
      if (this.options.accessTokenFactory() !== server.validToken) throw new Error("Unauthorized");
      this.isConnected = true;
      server.connections.add(this);
    }
    async invoke(method: string, id: string) {
      if (server.joinError) throw new Error(server.joinError);
      this.joined = `${this.url} ${method} ${id}`;
    }
    lose() {
      if (!this.isConnected) return;
      this.isConnected = false;
      this.joined = null;
      server.connections.delete(this);
      this.closed();
    }
    async stop() {
      this.lose();
    }
  }
  class HubConnectionBuilder {
    private args!: [string, Options];
    withUrl(...args: [string, Options]) {
      this.args = args;
      return this;
    }
    configureLogging() {
      return this;
    }
    build() {
      return new HubConnection(...this.args);
    }
  }
  return { HubConnectionBuilder, LogLevel: { Warning: 3 } };
});

const BOARD = "/hubs/board JoinBoard board-1";
const MINUTE = 60_000;
const pass = (ms: number) => vi.advanceTimersByTimeAsync(ms);

beforeEach(() => {
  vi.useFakeTimers();
  Object.assign(server, { isUp: true, isSilent: false, joinError: null, validToken: "token-1", attempts: 0 });
  localStorage.setItem(TOKEN_STORAGE_KEY, "token-1");
  // Renews an expired access token, as every request does.
  vi.spyOn(apiClient, "get").mockImplementation(async (url, config) => {
    server.attempts++;
    await server.answer(apiClient.getUri({ ...config, url }), config?.timeout);
    localStorage.setItem(TOKEN_STORAGE_KEY, server.validToken);
    return { data: { count: 0 } };
  });
});

afterEach(() => {
  server.connections.clear();
  server.unanswered.clear();
  localStorage.clear();
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("live updates on a board", () => {
  const onBoardUpdated = vi.fn();
  const onAgentActivityUpdated = vi.fn();

  function openBoard() {
    onBoardUpdated.mockClear();
    onAgentActivityUpdated.mockClear();
    return renderHook(() => useBoardHub("board-1", onBoardUpdated, onAgentActivityUpdated));
  }

  function expectUpdatesToArrive() {
    onBoardUpdated.mockClear();
    onAgentActivityUpdated.mockClear();
    server.send(BOARD, "BoardUpdated");
    expect(onBoardUpdated).toHaveBeenCalledTimes(1);
    server.send(BOARD, "AgentActivityUpdated");
    expect(onAgentActivityUpdated).toHaveBeenCalledTimes(1);
  }

  it("arrive, and the board isn't loaded a second time just because of the connection", async () => {
    openBoard();
    await pass(MINUTE);

    expect(onBoardUpdated).not.toHaveBeenCalled();
    expect(server.attempts).toBe(1);
    expectUpdatesToArrive();
  });

  it("go on after the connection was lost, and what was missed is loaded", async () => {
    openBoard();
    await pass(MINUTE);

    server.loseConnections();
    await pass(2_000);

    expect(onBoardUpdated).toHaveBeenCalledTimes(1);
    expect(onAgentActivityUpdated).toHaveBeenCalledTimes(1);
    expectUpdatesToArrive();
  });

  it("go on even if the server was away for an hour, without asking for it all the time", async () => {
    openBoard();
    await pass(MINUTE);

    server.isUp = false;
    server.loseConnections();
    await pass(60 * MINUTE);
    expect(onBoardUpdated).not.toHaveBeenCalled();
    expect(server.attempts).toBeLessThan(130);

    server.isUp = true;
    await pass(30_000);
    expect(onBoardUpdated).toHaveBeenCalledTimes(1);
    expectUpdatesToArrive();

    // After the next loss, it doesn't take that long again.
    server.loseConnections();
    await pass(2_000);
    expectUpdatesToArrive();
  });

  it("go on after a network that stopped answering without saying so", async () => {
    openBoard();
    await pass(MINUTE);

    server.isSilent = true;
    // As the notification bell does every 30 seconds.
    void apiClient.get("/notifications/unread-count");
    server.loseConnections();
    await pass(5 * MINUTE);
    server.isSilent = false;
    await pass(MINUTE);

    expectUpdatesToArrive();
  });

  it("go on if the access token has expired by the time that the connection is lost", async () => {
    openBoard();
    await pass(MINUTE);

    server.validToken = "token-2";
    server.loseConnections();
    await pass(2_000);

    expectUpdatesToArrive();
  });

  it("start later if the first attempt fails", async () => {
    server.isUp = false;
    openBoard();
    await pass(5_000);
    server.isUp = true;
    await pass(30_000);

    expect(onBoardUpdated).toHaveBeenCalledTimes(1);
    expectUpdatesToArrive();
  });

  it("start later if something goes wrong on the server at first", async () => {
    server.joinError = "An unexpected error occurred invoking 'JoinBoard' on the server.";
    openBoard();
    await pass(5_000);
    server.joinError = null;
    await pass(30_000);

    expect(server.connections.size).toBe(1);
    expectUpdatesToArrive();
  });

  it("aren't asked for again if the server refuses", async () => {
    server.joinError =
      "An unexpected error occurred invoking 'JoinBoard' on the server. HubException: You are not a member of this board.";
    openBoard();
    await pass(5 * MINUTE);

    expect(server.attempts).toBe(1);
    expect(server.connections.size).toBe(0);
  });

  it.each(["is connected", "waits to try again", "checks the session"])("end when the page is closed while it %s", async (state) => {
    const { unmount } = openBoard();
    await pass(MINUTE);
    if (state === "waits to try again") server.isUp = false;
    if (state === "checks the session") {
      server.validToken = "token-2";
      vi.mocked(apiClient.get).mockImplementation(() => new Promise((resolve) => setTimeout(resolve, 5_000)));
    }
    if (state !== "is connected") server.loseConnections();
    await pass(3_500);

    unmount();
    server.isUp = true;
    server.attempts = 0;
    await pass(5 * MINUTE);

    expect(server.connections.size).toBe(0);
    expect(server.attempts).toBe(0);
    expect(onBoardUpdated).not.toHaveBeenCalled();
  });
});

it("follows a workflow run in the same way", async () => {
  const onRunUpdated = vi.fn();
  renderHook(() => useWorkflowRunHub("run-1", onRunUpdated));
  await pass(MINUTE);
  server.send("/hubs/workflow JoinRun run-1", "StepUpdated");
  server.send("/hubs/workflow JoinRun run-1", "RunUpdated");
  expect(onRunUpdated).toHaveBeenCalledTimes(2);

  server.loseConnections();
  await pass(2_000);
  expect(onRunUpdated).toHaveBeenCalledTimes(3);
  server.send("/hubs/workflow JoinRun run-1", "StepUpdated");
  expect(onRunUpdated).toHaveBeenCalledTimes(4);
});
