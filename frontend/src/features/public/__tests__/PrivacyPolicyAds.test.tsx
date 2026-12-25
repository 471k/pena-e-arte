import { afterEach, describe, expect, it, vi } from "vitest";
import { render } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import authReducer from "@/features/auth/authSlice";
import { PrivacyPolicyPage } from "@/features/public";
import { LEGAL_LAST_UPDATED, LEGAL_VERSION, PRIVACY_LAST_UPDATED } from "@/features/public/legal/legalMeta";

// META-PIXEL §5.5: Legal's two texts (24 Dec 2026), word for word, and only where the site has Meta's pixel.
const SECTION_7 = "Meta (advertising): if you agree to ad cookies, Meta receives information about your visit to our pages for studios, such as the page address, your IP address and browser details, and whether a studio sign-up was completed. We do not send Meta your name, email or phone number.";
const SECTION_13 = "If you agree, we also use Meta’s cookies to see whether our ads bring studios to TattooOS. They are off unless you allow them. You can change your choice at any time under Cookie settings at the bottom of the page.";

const plain = (node: Element | null | undefined): string => node?.textContent?.replace(/\s+/g, " ").trim() ?? "";

function renderPolicy(): { section: (start: string) => Element } {
  render(
    <Provider store={configureStore({ reducer: { auth: authReducer } })}>
      <MemoryRouter><PrivacyPolicyPage /></MemoryRouter>
    </Provider>,
  );
  return {
    section: (start) => [...document.querySelectorAll("h2")].find((h) => h.textContent?.startsWith(start))!.closest("section")!,
  };
}

afterEach(() => { vi.unstubAllEnvs(); });

describe("the Privacy Policy and Meta's pixel", () => {
  it("with a pixel id: a new item after Meta (Instagram), and a new last paragraph about cookies", () => {
    vi.stubEnv("VITE_META_PIXEL_ID", "123456789012345");
    const { section } = renderPolicy();
    const instagram = [...section("7.").querySelectorAll("li")].find((li) => li.textContent?.startsWith("Meta (Instagram)"));
    expect(plain(instagram?.nextElementSibling)).toBe(SECTION_7);
    expect(plain([...section("13.").querySelectorAll("p")].at(-1))).toBe(SECTION_13);
    expect(plain(document.body)).toContain(`Last updated: ${PRIVACY_LAST_UPDATED ?? LEGAL_LAST_UPDATED}. Version ${LEGAL_VERSION}.`);
  });

  it("without one, nothing about advertising, and the date of the other three pages", () => {
    renderPolicy();
    expect(plain(document.body)).not.toMatch(/advertising|Cookie settings|Meta’s cookies/);
    expect(plain(document.body)).toContain(`Last updated: ${LEGAL_LAST_UPDATED}. Version ${LEGAL_VERSION}.`);
  });
});
