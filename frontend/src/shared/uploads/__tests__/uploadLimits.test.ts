import { describe, it, expect } from "vitest";
import { FILE_TOO_LARGE_MESSAGE, MAX_UPLOAD_BYTES, MAX_UPLOAD_MB, UPLOAD_SIZE_HINT, isTooLarge } from "../uploadLimits";

// The server's copy is UploadLimits.cs (MaxFileBytes = 26,214,400; the same sentence). Both must say the same.
describe("upload size limit", () => {
  it("is 25 MB, the same number of bytes the server enforces", () => {
    expect(MAX_UPLOAD_MB).toBe(25);
    expect(MAX_UPLOAD_BYTES).toBe(26_214_400);
  });

  it("says the same sentence the server answers with", () => {
    expect(FILE_TOO_LARGE_MESSAGE).toBe("This file is too large. Files can be up to 25 MB.");
    expect(UPLOAD_SIZE_HINT).toBe("up to 25 MB each");
  });

  it("allows a file of exactly the limit and refuses one byte more", () => {
    expect(isTooLarge({ size: MAX_UPLOAD_BYTES })).toBe(false);
    expect(isTooLarge({ size: MAX_UPLOAD_BYTES - 1 })).toBe(false);
    expect(isTooLarge({ size: MAX_UPLOAD_BYTES + 1 })).toBe(true);
  });
});
