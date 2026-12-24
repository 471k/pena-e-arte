import { matchRoutes, parsePath } from "react-router-dom";
import { routes } from "./router";

/**
 * The page's address as the router writes it, "/clients/:id" for "/clients/7f3a…": what may leave the browser, for ids and
 * link tokens may not (SUPPORT-ASSISTANT D14). Null for an address that is no page of the app.
 */
export function pagePattern(address: string): string | null {
  const { pathname } = parsePath(address);
  const matches = pathname?.startsWith("/") && !pathname.startsWith("//") ? matchRoutes(routes, pathname) : null;
  if (!matches || matches.at(-1)!.route.path === "*") return null;
  const parts: string[] = matches.flatMap(({ route }) => (route.path ?? "").split("/")).filter(Boolean);
  return `/${parts.join("/")}`;
}
