import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { act, render, screen } from "@testing-library/react";

import { GoogleSignInButton } from "@/shared/components/GoogleSignInButton";

// The failure line blames the browser or a blocker, not Google (21 Dec): it shows when Google's script or button
// never arrives, which is almost always a blocker, a browser setting or no network to Google.
const FAILURE_LINE =
  "Google sign-in didn't load. Your browser or an ad blocker may be blocking it. You can sign in with your email instead.";

describe("GoogleSignInButton", () => {
  const originalGoogle = window.google;

  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    window.google = originalGoogle;
    vi.useRealTimers();
  });

  it("shows a fallback message when the Google SDK never loads", async () => {
    delete window.google;

    render(<GoogleSignInButton onCredential={vi.fn()} />);
    // It waits for the async script first, without a message and without a Tab stop.
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(screen.getByTestId("google-signin-button")).toHaveAttribute("inert");

    await act(async () => {
      await vi.advanceTimersByTimeAsync(8000);
    });

    expect(screen.getByRole("alert")).toHaveTextContent(FAILURE_LINE);
  });

  it("hides the button container when the SDK never loads", async () => {
    delete window.google;

    render(<GoogleSignInButton onCredential={vi.fn()} />);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(8000);
    });

    expect(screen.getByTestId("google-signin-button")).toHaveClass("hidden");
  });

  // Production, 25 Nov: in 4 of 5 loads this component mounted 17-25 ms before Google's async script defined
  // window.google, and the old check turned Google sign-in off for good.
  it("renders the button when Google's script arrives after the component has mounted", async () => {
    delete window.google;
    const renderButton = vi.fn((container: HTMLElement) => {
      const iframe = document.createElement("iframe");
      Object.defineProperty(iframe, "clientWidth",  { value: 300, configurable: true });
      Object.defineProperty(iframe, "clientHeight", { value: 44,  configurable: true });
      container.appendChild(iframe);
    });

    render(<GoogleSignInButton onCredential={vi.fn()} />);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(50);
    });
    window.google = {
      accounts: {
        id: { initialize: vi.fn(), renderButton, prompt: vi.fn(), disableAutoSelect: vi.fn(), cancel: vi.fn() },
      },
    };
    await act(async () => {
      await vi.advanceTimersByTimeAsync(300);
    });

    expect(renderButton).toHaveBeenCalledTimes(1);
    const container = screen.getByTestId("google-signin-button");
    expect(container).not.toHaveAttribute("inert");
    expect(container).not.toHaveClass("hidden");
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  describe("when the SDK is loaded", () => {
    const initialize   = vi.fn();
    const renderButton = vi.fn((container: HTMLElement) => {
      const iframe = document.createElement("iframe");
      Object.defineProperty(iframe, "clientWidth",  { value: 300, configurable: true });
      Object.defineProperty(iframe, "clientHeight", { value: 40,  configurable: true });
      container.appendChild(iframe);
    });

    beforeEach(() => {
      initialize.mockClear();
      renderButton.mockClear();
      window.google = {
        accounts: {
          id: {
            initialize,
            renderButton,
            prompt:             vi.fn(),
            disableAutoSelect:  vi.fn(),
            cancel:             vi.fn(),
          },
        },
      };
    });

    it("does not show the fallback message once the iframe renders", async () => {
      render(<GoogleSignInButton onCredential={vi.fn()} />);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(2500);
      });

      expect(screen.getByTestId("google-signin-button")).not.toHaveClass("hidden");
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

    it("shows the fallback message when the iframe never renders (0x0)", async () => {
      renderButton.mockImplementation((container: HTMLElement) => {
        container.appendChild(document.createElement("iframe"));
      });

      render(<GoogleSignInButton onCredential={vi.fn()} />);

      await act(async () => {
        await vi.advanceTimersByTimeAsync(2500);
      });

      expect(screen.getByRole("alert")).toHaveTextContent(FAILURE_LINE);
    });

    // Release gate, 25 Nov: in Google's refusal state the iframe is 0x0 but tabbable. Until it is
    // sized, our container must be inert (no Tab stop) and unseen, not only after the 2.5 s check.
    // 21 Dec: unseen means opacity-0, NEVER invisible. Google's FedCM button (real Chrome) doesn't size its
    // frame inside a visibility: hidden container, so with invisible it never appeared.
    it("keeps the container inert and see-through (never invisible) while Google has not sized its button", async () => {
      renderButton.mockImplementation((container: HTMLElement) => {
        container.appendChild(document.createElement("iframe"));
      });

      render(<GoogleSignInButton onCredential={vi.fn()} />);
      const container = screen.getByTestId("google-signin-button");

      // Elapsed time after each step: 0, 100, 1000, 2400 ms.
      let elapsed = 0;
      for (const step of [0, 100, 900, 1400]) {
        await act(async () => {
          await vi.advanceTimersByTimeAsync(step);
        });
        elapsed += step;
        expect(container, `at ${elapsed} ms`).toHaveAttribute("inert");
        expect(container, `at ${elapsed} ms`).toHaveClass("opacity-0");
        expect(container, `at ${elapsed} ms`).not.toHaveClass("invisible");
        expect(container, `at ${elapsed} ms`).not.toHaveClass("hidden");
      }

      await act(async () => {
        await vi.advanceTimersByTimeAsync(200);
      });
      expect(container).toHaveClass("hidden");
      expect(container).toHaveAttribute("inert");
    });

    it("reveals the button as soon as Google sizes it, not at the 2.5 s deadline", async () => {
      let iframe: HTMLIFrameElement | null = null;
      renderButton.mockImplementation((container: HTMLElement) => {
        iframe = document.createElement("iframe");
        container.appendChild(iframe);
      });

      render(<GoogleSignInButton onCredential={vi.fn()} />);
      const container = screen.getByTestId("google-signin-button");
      expect(container).toHaveAttribute("inert");

      // Google sizes its iframe at ~300 ms, as measured on production.
      await act(async () => {
        await vi.advanceTimersByTimeAsync(250);
      });
      Object.defineProperty(iframe, "clientWidth",  { value: 300, configurable: true });
      Object.defineProperty(iframe, "clientHeight", { value: 44,  configurable: true });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(100);
      });

      expect(container).not.toHaveAttribute("inert");
      expect(container).not.toHaveClass("opacity-0");
      expect(container).not.toHaveClass("invisible");
      expect(container).not.toHaveClass("hidden");
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

    it("is never invisible while it waits for Google's script either", async () => {
      delete window.google;
      render(<GoogleSignInButton onCredential={vi.fn()} />);
      const container = screen.getByTestId("google-signin-button");

      for (const step of [0, 1000, 3000, 3900]) {
        await act(async () => {
          await vi.advanceTimersByTimeAsync(step);
        });
        expect(container).toHaveAttribute("data-status", "loading");
        expect(container).toHaveClass("opacity-0");
        expect(container).not.toHaveClass("invisible");
      }
    });

    it("initializes with the credential callback wired to onCredential", () => {
      const onCredential = vi.fn();
      render(<GoogleSignInButton onCredential={onCredential} />);

      const config = initialize.mock.calls[0][0] as { callback: (r: { credential: string }) => void };
      config.callback({ credential: "test-credential" });

      expect(onCredential).toHaveBeenCalledWith("test-credential");
    });
  });
});
