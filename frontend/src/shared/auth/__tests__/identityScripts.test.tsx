import { describe, it, expect, afterEach, vi } from "vitest";
import { render, cleanup, fireEvent } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import indexHtml from "../../../../index.html?raw";
import { OAuthButtons } from "@/shared/components/OAuthButtons";
import { loadGoogleIdentity } from "@/shared/auth/identityScripts";

// hl=en: without it Google's button speaks the browser's language on an English page.
const GOOGLE = "https://accounts.google.com/gsi/client?hl=en";
const APPLE = "https://appleid.cdn-apple.com/appleauth/static/jsapi/appleid/1/en_US/appleid.auth.js";
const tags = (src: string) => Array.from(document.scripts).filter((script) => script.src === src);
const buttons = () => render(<MemoryRouter><OAuthButtons onToken={async () => undefined} /></MemoryRouter>);

afterEach(() => {
  cleanup();
  vi.unstubAllEnvs();
  document.querySelectorAll("head script").forEach((script) => script.remove());
});

describe("Google's and Apple's sign-in scripts (22 Dec 2026)", () => {
  it("are not in index.html, which every page starts from", () => {
    expect(indexHtml).not.toMatch(/accounts\.google\.com|appleid/i);
  });

  it("Google's is added once, however often the sign-in buttons appear", () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "");
    expect(tags(GOOGLE)).toHaveLength(0);
    buttons().unmount();
    buttons();
    expect(tags(GOOGLE)).toHaveLength(1);
    expect(tags(GOOGLE)[0].async).toBe(true);
  });

  it("Apple's is added only when its button can be shown", () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "");
    buttons().unmount();
    expect(tags(APPLE)).toHaveLength(0);
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "app.example.signin");
    buttons();
    expect(tags(APPLE)).toHaveLength(1);
  });

  it("a script that couldn't be fetched is asked for again the next time", () => {
    loadGoogleIdentity();
    const first = tags(GOOGLE)[0];
    fireEvent.error(first);
    expect(tags(GOOGLE)).toHaveLength(0);
    loadGoogleIdentity();
    expect(tags(GOOGLE)).toHaveLength(1);
    expect(tags(GOOGLE)[0]).not.toBe(first);
  });
});
