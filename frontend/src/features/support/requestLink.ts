/** The address of the person's support request: any page with the help button opens the window at it. The emails about a reply link to it. */
export const REQUEST_SEARCH = "?chat=request";

export const asksForRequest = (search: string): boolean => new URLSearchParams(search).get("chat") === "request";

/** The rest of the address, so a reload or Back doesn't open the window again. */
export function withoutRequest(search: string): string {
  const params = new URLSearchParams(search);
  params.delete("chat");
  return params.toString();
}
