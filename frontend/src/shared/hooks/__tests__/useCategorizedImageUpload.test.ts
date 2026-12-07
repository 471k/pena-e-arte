import { describe, it, expect, vi, beforeAll } from "vitest";
import { act, renderHook } from "@testing-library/react";
import { useCategorizedImageUpload } from "@/shared/hooks/useCategorizedImageUpload";

beforeAll(() => {
  URL.createObjectURL = vi.fn(() => "blob:preview");
  URL.revokeObjectURL = vi.fn();
});

function fileList(...files: File[]): FileList {
  return Object.assign(files, { item: (i: number) => files[i] ?? null }) as unknown as FileList;
}

describe("useCategorizedImageUpload — C06: a failed upload can be retried with the same file", () => {
  it("retries the same File and becomes done when the second attempt works", async () => {
    const photo = new File(["x"], "area.png", { type: "image/png" });
    const upload = vi.fn<(f: File) => Promise<string | null>>()
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce("https://media.example.com/area.png");
    const { result } = renderHook(() => useCategorizedImageUpload({ maxImages: 6, upload }));

    await act(() => result.current.pick(fileList(photo)));
    expect(result.current.images[0].status).toBe("error");

    await act(() => result.current.retry(result.current.images[0].id));
    expect(upload).toHaveBeenCalledTimes(2);
    expect(upload.mock.calls[1][0]).toBe(photo);
    expect(result.current.images[0].status).toBe("done");
    expect(result.current.doneUrls()).toEqual(["https://media.example.com/area.png"]);
  });

  it("does nothing for an image that was removed", async () => {
    const upload = vi.fn<(f: File) => Promise<string | null>>().mockResolvedValue(null);
    const { result } = renderHook(() => useCategorizedImageUpload({ maxImages: 6, upload }));
    await act(() => result.current.pick(fileList(new File(["x"], "a.png", { type: "image/png" }))));
    const id = result.current.images[0].id;
    act(() => result.current.remove(id));
    await act(() => result.current.retry(id));
    expect(upload).toHaveBeenCalledTimes(1);
  });
});

// The per-file size limit (7 Dec 2026): the booking forms (signed in and guest) and "add reference images" all pick
// their files through this hook.
describe("useCategorizedImageUpload — a file over the size limit", () => {
  function oversized(name: string): File {
    const file = new File(["x"], name, { type: "image/png" });
    Object.defineProperty(file, "size", { value: 25 * 1024 * 1024 + 1 });
    return file;
  }

  it("is left out with the reason, is never sent, and the files that fit still upload", async () => {
    const small = new File(["x"], "small.png", { type: "image/png" });
    const upload = vi.fn<(f: File) => Promise<string | null>>().mockResolvedValue("https://media.example.com/small.png");
    const { result } = renderHook(() => useCategorizedImageUpload({ maxImages: 6, upload }));

    await act(() => result.current.pick(fileList(oversized("huge.png"), small)));

    expect(result.current.error).toBe("This file is too large. Files can be up to 25 MB.");
    expect(upload).toHaveBeenCalledTimes(1);
    expect(upload.mock.calls[0][0]).toBe(small);
    expect(result.current.images).toHaveLength(1);
    expect(result.current.images[0].status).toBe("done");
  });

  it("a file of exactly the limit is accepted", async () => {
    const atLimit = new File(["x"], "limit.png", { type: "image/png" });
    Object.defineProperty(atLimit, "size", { value: 25 * 1024 * 1024 });
    const upload = vi.fn<(f: File) => Promise<string | null>>().mockResolvedValue("https://media.example.com/limit.png");
    const { result } = renderHook(() => useCategorizedImageUpload({ maxImages: 6, upload }));

    await act(() => result.current.pick(fileList(atLimit)));

    expect(result.current.error).toBeNull();
    expect(upload).toHaveBeenCalledTimes(1);
  });
});
