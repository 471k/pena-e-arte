import { describe, it, expect, vi, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";

import { OAuthButtons } from "@/shared/components/OAuthButtons";

// OAUTH-ERROR-HIDDEN (21 Dec 2026): before this, every rejection that wasn't an Error read
// "Sign-in failed. Please try again.", including the API's "No account found …".

vi.mock("@/shared/components/GoogleSignInButton", () => ({
  GoogleSignInButton: ({ onCredential }: { onCredential: (credential: string) => void }) => (
    <button type="button" onClick={() => onCredential("fake-google-id-token")}>Continue with Google</button>
  ),
}));

const appleSignIn = vi.fn<() => Promise<string>>();
vi.mock("@/shared/hooks/useAppleSignIn", () => ({ useAppleSignIn: () => appleSignIn }));

const LINKS = { client: "/client-register?studioId=s-1", studio: "/register" };
const NO_ACCOUNT = "No account found with this email. Please register first.";
const NO_ACCOUNT_ERROR = { status: 422, data: { status: 422, message: NO_ACCOUNT, code: "OAUTH_NO_ACCOUNT" } };

afterEach(() => { cleanup(); vi.unstubAllEnvs(); appleSignIn.mockReset(); });

async function googleRejectsWith(reason: unknown, links: typeof LINKS | "none" = LINKS): Promise<void> {
  const onToken = vi.fn(() => Promise.reject(reason));
  render(
    <MemoryRouter>
      <OAuthButtons onToken={onToken} signUpLinks={links === "none" ? undefined : links} />
    </MemoryRouter>,
  );
  await userEvent.setup().click(screen.getByRole("button", { name: "Continue with Google" }));
}

describe("OAuthButtons: what a refused sign-in says", () => {
  it("shows the server's message for a 422", async () => {
    await googleRejectsWith({ status: 422, data: { status: 422, message: "This account is not allowed here." } });
    expect(await screen.findByRole("alert")).toHaveTextContent("This account is not allowed here.");
    expect(screen.queryByRole("link", { name: "Sign up" })).not.toBeInTheDocument();
  });

  it("OAUTH_NO_ACCOUNT: the server's message and both sign-up links, with the page's hrefs", async () => {
    await googleRejectsWith(NO_ACCOUNT_ERROR);
    expect(await screen.findByRole("alert")).toHaveTextContent(NO_ACCOUNT);
    expect(screen.getByRole("link", { name: "Sign up" })).toHaveAttribute("href", "/client-register?studioId=s-1");
    expect(screen.getByRole("link", { name: "Start your free trial" })).toHaveAttribute("href", "/register");
  });

  it("OAUTH_NO_ACCOUNT without links (the sign-up page): the message alone", async () => {
    await googleRejectsWith(NO_ACCOUNT_ERROR, "none");
    expect(await screen.findByRole("alert")).toHaveTextContent(NO_ACCOUNT);
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  it("the same message without the code gets no links (the page never matches English text)", async () => {
    await googleRejectsWith({ status: 422, data: { status: 422, message: NO_ACCOUNT } });
    expect(await screen.findByRole("alert")).toHaveTextContent(NO_ACCOUNT);
    expect(screen.queryByRole("link", { name: "Sign up" })).not.toBeInTheDocument();
  });

  it("a 429 gets the rate-limit words", async () => {
    await googleRejectsWith({ status: 429, data: { status: 429, message: "Too Many Requests" } });
    expect(await screen.findByRole("alert")).toHaveTextContent("Too many sign-in attempts. Please try again in a few minutes.");
  });

  it("a 500 gets the server-side words, not the server's generic sentence", async () => {
    await googleRejectsWith({ status: 500, data: { status: 500, message: "An unexpected error occurred." } });
    expect(await screen.findByRole("alert"))
      .toHaveTextContent("Something went wrong on our side. Please try again, or sign in with your email.");
  });

  it("a network failure gets the email form's words", async () => {
    await googleRejectsWith({ status: "FETCH_ERROR", error: "TypeError: Failed to fetch" });
    expect(await screen.findByRole("alert")).toHaveTextContent("Unable to reach the server. Please try again.");
  });

  it("an Error shows its message", async () => {
    await googleRejectsWith(new Error("Y went wrong"));
    expect(await screen.findByRole("alert")).toHaveTextContent("Y went wrong");
  });

  it("anything else shows the generic line", async () => {
    await googleRejectsWith(42);
    expect(await screen.findByRole("alert")).toHaveTextContent("Sign-in failed. Please try again.");
  });

  it("Apple: closing Apple's window shows nothing", async () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "fake-apple-client-id");
    appleSignIn.mockRejectedValue(new Error("popup_closed_by_user: the user did cancel"));
    render(<MemoryRouter><OAuthButtons onToken={vi.fn()} signUpLinks={LINKS} /></MemoryRouter>);
    await userEvent.setup().click(screen.getByRole("button", { name: "Continue with Apple" }));
    await vi.waitFor(() => expect(appleSignIn).toHaveBeenCalled());
    await vi.waitFor(() => expect(screen.getByRole("button", { name: "Continue with Apple" })).toBeEnabled());
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("Apple: a server answer is shown like Google's", async () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "fake-apple-client-id");
    appleSignIn.mockResolvedValue("fake-apple-id-token");
    const onToken = vi.fn(() => Promise.reject(NO_ACCOUNT_ERROR));
    render(<MemoryRouter><OAuthButtons onToken={onToken} signUpLinks={LINKS} /></MemoryRouter>);
    await userEvent.setup().click(screen.getByRole("button", { name: "Continue with Apple" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(NO_ACCOUNT);
    expect(screen.getByRole("link", { name: "Start your free trial" })).toBeInTheDocument();
  });
});
