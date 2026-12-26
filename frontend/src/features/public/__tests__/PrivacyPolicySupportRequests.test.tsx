import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import authReducer from "@/features/auth/authSlice";
import { PrivacyPolicyPage } from "@/features/public";
import type * as LegalMeta from "@/features/public/legal/legalMeta";

// SUPPORT-REQUEST-POLICY: Legal's five lines (24 Dec 2026), word for word. They are published by the policy's date alone.
const published = vi.hoisted((): { on: string | null } => ({ on: null }));
vi.mock("@/features/public/legal/legalMeta", async (original) => ({
  ...(await original<typeof LegalMeta>()),
  get PRIVACY_LAST_UPDATED() { return published.on; },
}));

const ADDED: ReadonlyArray<{ section: string; text: string }> = [
  { section: "1.", text: ", and of support requests you send to your studio" },
  { section: "1.", text: " support requests you send to us," },
  { section: "2.", text: "Support requests, with any pictures you attach. If you write to us without an account, your email address." },
  { section: "4.", text: "Answer support requests: contract, or our legitimate interest in helping people who write to us." },
  {
    section: "8.",
    text: "Support requests: 24 months after they are closed; pictures in them 12 months. If you are a client and ask for erasure, we delete your requests within 30 days. Requests that artists and owners send as part of their work are kept for the full period.",
  },
];

/** The text of each section, by the start of its heading, and the line with the date. */
function readPolicy(date: string | null): { sections: Map<string, string>; dateLine: string } {
  published.on = date;
  render(
    <Provider store={configureStore({ reducer: { auth: authReducer } })}>
      <MemoryRouter><PrivacyPolicyPage /></MemoryRouter>
    </Provider>,
  );
  const plain = (node: Element): string => (node.textContent ?? "").replace(/\s+/g, " ");
  const sections = new Map([...document.querySelectorAll("section")]
    .filter((s) => /^\d+\. /.test(s.querySelector("h2")?.textContent ?? ""))
    .map((s) => [s.querySelector("h2")!.textContent!.split(" ")[0], plain(s)]));
  const dateLine = [...document.querySelectorAll("p")].map(plain).find((t) => t.startsWith("Last updated:"))!;
  cleanup();
  return { sections, dateLine };
}

afterEach(() => { vi.unstubAllEnvs(); });

describe("the Privacy Policy and support requests", () => {
  // The notice has to be out for a week first. On the day it names, set the date in legalMeta.ts and delete this test.
  it("isn't published yet: the policy has no date of its own", async () => {
    const real = await vi.importActual<typeof LegalMeta>("@/features/public/legal/legalMeta");
    expect(real.PRIVACY_LAST_UPDATED).toBeNull();
  });

  it("without the date, says nothing about them and shows the date of the other three pages", () => {
    const { sections, dateLine } = readPolicy(null);
    expect(sections.size).toBe(14);
    expect([...sections.values()].join(" ")).not.toMatch(/support request/i);
    expect(dateLine).toMatch(/^Last updated: 16 December 2026\./);
  });

  it("with the date, has the five lines and nothing else that is new, without a pixel ID too", () => {
    const before = readPolicy(null).sections;
    const after = readPolicy("5 January 2027");
    expect(after.dateLine).toMatch(/^Last updated: 5 January 2027\./);
    for (const [section, text] of after.sections) {
      const added = ADDED.filter((a) => a.section === section);
      for (const { text: line } of added) expect(text.split(line)).toHaveLength(2);
      expect(added.reduce((rest, { text: line }) => rest.replace(line, ""), text), `section ${section}`).toBe(before.get(section));
    }
    expect([...after.sections.values()].join(" ")).not.toMatch(/advertising|Meta’s cookies/);
  });

  it("with the date and a pixel ID, has all seven texts", () => {
    vi.stubEnv("VITE_META_PIXEL_ID", "123456789012345");
    const { sections } = readPolicy("5 January 2027");
    for (const { section, text } of ADDED) expect(sections.get(section)).toContain(text);
    expect(sections.get("7.")).toContain("Meta (advertising): if you agree to ad cookies");
    expect(sections.get("13.")).toContain("If you agree, we also use Meta’s cookies");
  });
});
