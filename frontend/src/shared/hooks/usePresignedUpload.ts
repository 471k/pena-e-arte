import { useState } from "react";
import { usePresignUploadMutation } from "@/shared/api/filesApi";
import { FILE_TOO_LARGE_MESSAGE, isTooLarge } from "@/shared/uploads/uploadLimits";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";

export interface UsePresignedUploadResult {
  upload: (file: File, objectKey: string) => Promise<string | null>;
  isUploading: boolean;
  uploadError: string | null;
  clearError: () => void;
}

export function usePresignedUpload(): UsePresignedUploadResult {
  const [presign] = usePresignUploadMutation();
  const [isUploading, setIsUploading] = useState(false);
  const [uploadError, setUploadError] = useState<string | null>(null);

  async function upload(file: File, objectKey: string): Promise<string | null> {
    // Said before anything is sent. The server refuses the same file (422) if this check is ever skipped.
    if (isTooLarge(file)) {
      setUploadError(FILE_TOO_LARGE_MESSAGE);
      return null;
    }
    setIsUploading(true);
    setUploadError(null);
    try {
      const result = await presign({ objectKey, contentType: file.type, sizeBytes: file.size });
      if ("error" in result) {
        // The server says why it refused, for example that the studio is at its storage limit.
        setUploadError(extractErrorMessage(result.error, "Failed to get upload URL."));
        return null;
      }
      const putResp = await fetch(result.data.uploadUrl, {
        method:  "PUT",
        body:    file,
        headers: { "Content-Type": file.type },
      });
      if (!putResp.ok) {
        setUploadError("File upload failed.");
        return null;
      }
      return result.data.publicUrl;
    } catch {
      setUploadError("Upload failed. Please try again.");
      return null;
    } finally {
      setIsUploading(false);
    }
  }

  return { upload, isUploading, uploadError, clearError: () => setUploadError(null) };
}
