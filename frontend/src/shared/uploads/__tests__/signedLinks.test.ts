import { describe, expect, it } from "vitest";
import { hasExtension, signedLinkLifetimeMs } from "../signedLinks";

describe("signedLinkLifetimeMs", () => {
  it("reads the lifetime from the link", () => {
    expect(signedLinkLifetimeMs("https://s.test/a.jpg?X-Amz-Date=20261214T100000Z&X-Amz-Expires=900")).toBe(900_000);
  });

  it.each(["https://s.test/a.jpg", "https://s.test/a.jpg?v=2", "https://s.test/a.jpg?X-Amz-Expires=soon", ""])(
    "a link that never expires has none: %s", (url) => {
      expect(signedLinkLifetimeMs(url)).toBeNull();
    });
});

describe("hasExtension", () => {
  it("ignores a signed link's query", () => {
    expect(hasExtension("https://s.test/consent/form.PDF?X-Amz-Signature=abc", "pdf")).toBe(true);
  });

  it("does not take the extension from the query", () => {
    expect(hasExtension("https://s.test/photo.jpg?name=x.pdf", "pdf")).toBe(false);
  });
});
