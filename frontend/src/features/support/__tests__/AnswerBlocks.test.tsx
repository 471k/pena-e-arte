import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { AnswerBlocks } from "../components/AnswerBlocks";
import type { AnswerBlock, AnswerSpan } from "../support.types";

const span = (text: string, more: Partial<AnswerSpan> = {}): AnswerSpan => ({ text, bold: false, link: null, ...more });
const show = (blocks: AnswerBlock[]) => {
  const onOpenPage = vi.fn();
  return { onOpenPage, ...render(<AnswerBlocks blocks={blocks} onOpenPage={onOpenPage} />) };
};
const paragraph = (...spans: AnswerSpan[]): AnswerBlock => ({ kind: "paragraph", items: [spans] });

describe("AnswerBlocks", () => {
  it("shows paragraphs, bold names, points and numbered steps", () => {
    show([
      paragraph(span("Open "), span("Deposit rules", { bold: true }), span(".")),
      { kind: "bullets", items: [[span("One")], [span("Two")]] },
      { kind: "steps", items: [[span("First")], [span("Second")], [span("Third")]] },
    ]);

    expect(screen.getByText("Deposit rules").tagName).toBe("STRONG");
    const [bullets, steps] = screen.getAllByRole("list");
    expect([bullets.tagName, bullets.children.length]).toEqual(["UL", 2]);
    expect([steps.tagName, steps.children.length]).toEqual(["OL", 3]);
  });

  it("a page of the app opens in the app, an https address in a new tab that knows nothing about this one", async () => {
    const { onOpenPage } = show([paragraph(span("Rules", { link: "/deposit-rules" }), span("POK", { link: "https://pokpay.io/help" }))]);

    await userEvent.click(screen.getByRole("link", { name: "Rules" }));
    expect(onOpenPage).toHaveBeenCalledExactlyOnceWith("/deposit-rules");
    const outside = screen.getByRole("link", { name: "POK" });
    expect(outside).toHaveAttribute("href", "https://pokpay.io/help");
    expect(outside).toHaveAttribute("target", "_blank");
    expect(outside).toHaveAttribute("rel", "noopener noreferrer");
  });

  // The server drops these already. This is the second door.
  it.each([
    "javascript:alert(1)", "JaVaScRiPt:alert(1)", " javascript:alert(1)", "data:text/html,<script>alert(1)</script>", "http://evil.example",
    "//evil.example", "/\\evil.example", "/no-such-page", "https://", "mailto:a@example.com", "",
  ])("the link %j is shown as plain words", (link) => {
    show([paragraph(span("Press here", { link }))]);
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
    expect(screen.getByText("Press here")).toBeInTheDocument();
  });

  it("text that looks like HTML or Markdown stays text", () => {
    const text = '<img src=x onerror="alert(1)"> **bold** [link](javascript:alert(1)) <script>alert(1)</script>';
    const { container } = show([paragraph(span(text)), { kind: "bullets", items: [[span(text, { bold: true })]] }]);
    expect(container.querySelector("img, script, a")).toBeNull();
    expect(screen.getAllByText(text)).toHaveLength(2);
  });

  it("a very long word may break, so it never widens the window", () => {
    const { container } = show([paragraph(span("a".repeat(3_000)))]);
    expect(container.firstElementChild).toHaveClass("[overflow-wrap:anywhere]");
  });
});
