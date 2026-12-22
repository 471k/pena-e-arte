import type { PublicStudioResponse } from "../../publicApi";

/** "Rruga Myslym Shyri 42, 2nd floor, Tirana", or the city alone for a studio that gave no street. */
export function studioAddress(studio: Pick<PublicStudioResponse, "addressLine1" | "addressLine2" | "city">): string {
  return studio.addressLine1
    ? [studio.addressLine1, studio.addressLine2, studio.city].filter(Boolean).join(", ")
    : studio.city;
}

/** Up to two initials: "Kreku Studio" → "KS". */
export function initialsOf(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((word) => word[0].toUpperCase()).join("");
}
