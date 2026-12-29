import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";

describe("App routing", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    window.history.pushState({}, "", "/");
  });

  it("renders the dashboard at the root route", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue({
        ok: true,
        json: async () => ({ status: "ok", storagePath: "/data", databaseConnected: true }),
      }),
    );

    render(<App />);

    // The app shows once the server has said whether anyone needs to sign in.
    expect(await screen.findByText(/system status/i)).toBeInTheDocument();
  });

  it("renders the templates list at /templates", async () => {
    window.history.pushState({}, "", "/templates");
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: true, json: async () => [] }));

    render(<App />);

    expect(await screen.findByRole("heading", { name: "Templates" })).toBeInTheDocument();
  });

  it("renders the settings page at /settings", async () => {
    window.history.pushState({}, "", "/settings");
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = typeof input === "string" ? input : input.toString();

        if (url.endsWith("/api/printers")) {
          return { ok: true, json: async () => [] } as Response;
        }

        return {
          ok: true,
          json: async () => ({ status: "ok", storagePath: "/data", databaseConnected: true }),
        } as Response;
      }),
    );

    render(<App />);

    expect(await screen.findByRole("heading", { name: "Settings" })).toBeInTheDocument();
  });

  it("renders the printers page at /printers", async () => {
    window.history.pushState({}, "", "/printers");
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: true, json: async () => [] }));

    render(<App />);

    expect(await screen.findByText(/no printers configured yet/i)).toBeInTheDocument();
  });

  describe("for a guest", () => {
    const template = {
      id: 7, name: "Cable tag", description: null, category: "Office", tags: [], status: "Draft", currentVersionNumber: 1,
      widthMm: 40, heightMm: 12, previewImageUrl: null, sourceLbxUrl: null, createdAt: "2026-09-01T00:00:00Z",
      updatedAt: "2026-09-01T00:00:00Z", isPublic: true, ownerName: null, canEdit: false, isMine: false,
    };

    function openAt(path: string) {
      window.history.pushState({}, "", path);
      vi.stubGlobal(
        "fetch",
        vi.fn(async (input: RequestInfo | URL) => {
          const url = String(input);
          const body = url.endsWith("/auth/state") ? { hasUsers: true, user: null, guestPrinting: true } : [template];
          return { ok: true, status: 200, json: async () => body } as Response;
        }),
      );
      render(<App />);
    }

    it("starts at the templates, to design and print", async () => {
      openAt("/");

      expect(await screen.findByRole("link", { name: "Cable tag" })).toHaveAttribute("href", "/templates/7/edit");
      expect(screen.getByRole("link", { name: "Print" })).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "New Template" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /duplicate/i })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Sign in" })).toBeInTheDocument();
      for (const name of [/download/i, /edit/i, /delete/i, /rename/i, /import/i, "Mine", "Settings", "Print Jobs"]) {
        expect(screen.queryByRole("link", { name })).not.toBeInTheDocument();
        expect(screen.queryByRole("button", { name })).not.toBeInTheDocument();
      }
    });

    it.each(["/settings", "/print-jobs", "/printers", "/about"])("asks to sign in at %s", async (path) => {
      openAt(path);

      expect(await screen.findByText(/this page needs an account/i)).toBeInTheDocument();
      expect(window.location.pathname).toBe(path);
    });
  });
});
