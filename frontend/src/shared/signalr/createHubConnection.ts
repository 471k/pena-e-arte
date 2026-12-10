import { HttpTransportType, HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import type { HubConnection } from "@microsoft/signalr";
import { createForeverRetryPolicy } from "./reconnectPolicy";

/**
 * Builds every SignalR connection in the app.
 *
 * RT4: `accessToken` is asked for the token each time the connection starts or reconnects (useHubAuth's, renewed
 * when it is about to expire), never captured once. The server closes a connection when its token expires
 * (HubEndpointExtensions), and the automatic reconnect then connects with the current token; each hook joins its
 * groups again on every connect.
 *
 * Production runs more than one API replica. SignalR's default connect sequence is a "negotiate"
 * request followed by the real connection request, and the second one must reach the SAME server
 * that answered the first — otherwise it fails with a 404 and the client sits "Offline" until a
 * retry happens to land on the right pod (found 2026-09-25: negotiate hit one pod, the WebSocket
 * upgrade hit the other, on every hub). Connecting over WebSockets with `skipNegotiation` removes
 * the first request, so any pod can accept the connection; the Redis backplane on the API then
 * carries messages between pods.
 *
 * Only production builds do this. In dev the Vite proxy doesn't reliably forward WebSocket
 * upgrades (see useSignalR.ts) and there is a single API process, so the default negotiation with
 * its long-polling/SSE fallbacks is kept there.
 *
 * Every connection reconnects forever, at most a minute apart (RT3, see reconnectPolicy.ts), instead of
 * SignalR's default of four attempts in about 42 seconds.
 */
export function createHubConnection(
  hubUrl: string,
  accessToken: () => string | Promise<string>,
): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(hubUrl, {
      accessTokenFactory: accessToken,
      ...(import.meta.env.PROD
        ? { skipNegotiation: true, transport: HttpTransportType.WebSockets }
        : {}),
    })
    .withAutomaticReconnect(createForeverRetryPolicy())
    .configureLogging(LogLevel.Warning)
    .build();
}
