import type { ClientResponse } from "./clientsApi";

export function clientName(client: Pick<ClientResponse, "firstName" | "lastName">): string {
  return `${client.firstName} ${client.lastName}`.trim();
}
