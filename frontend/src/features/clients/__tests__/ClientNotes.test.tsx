import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { clientsApi, type ClientNote } from "../clientsApi";
import { ClientNotes } from "../components/ClientNotes";

// MESSAGES-REST P4 (22 Dec 2026): what the team writes about a client. Who may read, change and delete is the server's
// (ClientNotesTests); here it is what the person sees and where the keyboard is.

const note = (id: string, over: Partial<ClientNote> = {}): ClientNote => ({
  id, authorName: "Bora Demo", body: `Text of ${id}`, createdAt: "2026-12-22T13:05:00Z", editedAt: null, canEdit: true, canDelete: true, ...over,
});

let notes: ClientNote[] = [];
let status = 200;
let writes: { method: string; path: string; body: unknown }[] = [];
let refuse: { status: number; message?: string } | null = null;

async function write(request: Request, change: (body: string) => ClientNote | null) {
  const path = new URL(request.url).pathname.replace("/api/v1/", "");
  const body = request.method === "DELETE" ? null : ((await request.json()) as { body: string });
  writes.push({ method: request.method, path, body });
  if (refuse) return HttpResponse.json({ message: refuse.message }, { status: refuse.status });
  const changed = change(body?.body ?? "");
  return changed ? HttpResponse.json(changed) : new HttpResponse(null, { status: 204 });
}
const server = setupServer(
  http.get("http://localhost/api/v1/clients/c1/notes", ({ request }) => {
    if (status !== 200) return new HttpResponse(null, { status });
    const before = new URL(request.url).searchParams.get("before");
    const from = before ? notes.findIndex((n) => n.id === before) + 1 : 0;
    return HttpResponse.json(notes.slice(from, from + 20));
  }),
  http.post("http://localhost/api/v1/clients/c1/notes", ({ request }) => write(request, (body) => {
    notes = [note("new", { body }), ...notes];
    return notes[0];
  })),
  http.put("http://localhost/api/v1/clients/c1/notes/:id", ({ request, params }) => write(request, (body) => {
    notes = notes.map((n) => (n.id === params.id ? { ...n, body, editedAt: "2026-12-22T14:00:00Z" } : n));
    return notes.find((n) => n.id === params.id)!;
  })),
  http.delete("http://localhost/api/v1/clients/c1/notes/:id", ({ request, params }) => write(request, () => {
    notes = notes.filter((n) => n.id !== params.id);
    return null;
  })),
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "t1", name: "Demo Studio", timezone: "Europe/Tirane" })),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { notes = [note("n2"), note("n1")]; status = 200; writes = []; refuse = null; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function show(props: Partial<React.ComponentProps<typeof ClientNotes>> = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, [clientsApi.reducerPath]: clientsApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(clientsApi.middleware, studiosApi.middleware),
  });
  const ui = (more: Partial<React.ComponentProps<typeof ClientNotes>>) => (
    <Provider store={store}><ClientNotes clientId="c1" {...props} {...more} /></Provider>
  );
  const { rerender } = render(ui({}));
  return { again: (more: Partial<React.ComponentProps<typeof ClientNotes>>) => rerender(ui(more)) };
}
const field = () => screen.getByRole("textbox", { name: "New team note" });
const save = () => screen.getByRole("button", { name: "Save note" });
const items = async () => (await screen.findAllByRole("article")).map((a) => a.textContent);

it("shows who wrote what and when, in the studio's time, and what each note allows", async () => {
  notes = [
    note("mine", { body: "Two\nlines", editedAt: "2026-12-22T14:00:00Z" }),
    note("theirs", { authorName: "Olta Demo", canEdit: false }),
    note("read-only", { authorName: "Olta Demo", canEdit: false, canDelete: false }),
  ];
  show();
  expect(screen.getByTestId("notes-loading")).toBeInTheDocument();
  // 13:05 UTC is 14:05 in Tirana, whatever zone the tests run in. The text keeps its line break.
  expect(await items()).toEqual([
    "Bora Demo · 22 Dec 2026, 14:05 · editedTwo\nlinesEditDelete",
    "Olta Demo · 22 Dec 2026, 14:05Text of theirsDelete",
    "Olta Demo · 22 Dec 2026, 14:05Text of read-only",
  ]);
});

it("says who reads notes and what doesn't belong in them, before anything is written", async () => {
  notes = [];
  show();
  expect(field()).toHaveAccessibleDescription(
    "Only the owner and this client's artists see notes. Don't write health details here: they belong in the health profile.",
  );
  expect(await screen.findByText("No notes yet.")).toBeInTheDocument();
  expect(save()).toBeDisabled();
});

it("saves a note without the spaces around it, shows it first, and is ready for the next", async () => {
  const user = userEvent.setup();
  show();
  await screen.findAllByRole("article");
  await user.type(field(), "  Pays in cash.{Enter}Likes jazz. ");
  expect(writes).toEqual([]);  // Enter adds a line: it isn't a message
  await user.click(save());

  await waitFor(async () => expect((await items())[0]).toContain("Pays in cash.\nLikes jazz."));
  expect(writes).toEqual([{ method: "POST", path: "clients/c1/notes", body: { body: "Pays in cash.\nLikes jazz." } }]);
  expect(field()).toHaveValue("");
  expect(field()).toHaveFocus();
  expect(screen.getByRole("status")).toHaveTextContent("Note saved.");
});

it("a note that can't be saved stays in the field, with the server's reason", async () => {
  const user = userEvent.setup();
  show();
  await user.type(field(), "Keep me");
  refuse = { status: 409, message: "This client's data is being deleted, so you can't add a note." };
  await user.click(save());
  expect(await screen.findByRole("alert")).toHaveTextContent("This client's data is being deleted");
  expect(field()).toHaveValue("Keep me");
  expect(field()).toHaveFocus();

  refuse = { status: 500 };
  await user.click(save());
  await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("Couldn't save the note. Try again."));
});

it("edits in place and puts the keyboard back on Edit", async () => {
  const user = userEvent.setup();
  show();
  const first = within((await screen.findAllByRole("article"))[0]);
  await user.click(first.getByRole("button", { name: "Edit" }));
  const edit = first.getByRole("textbox", { name: "Edit team note" });
  expect(edit).toHaveFocus();
  await user.keyboard(", changed");
  await user.click(first.getByRole("button", { name: "Save note" }));

  await waitFor(async () => expect((await items())[0]).toContain("· editedText of n2, changed"));
  expect(writes).toEqual([{ method: "PUT", path: "clients/c1/notes/n2", body: { body: "Text of n2, changed" } }]);
  expect(within(screen.getAllByRole("article")[0]).getByRole("button", { name: "Edit" })).toHaveFocus();
});

it("asks before deleting; Cancel changes nothing, and after deleting the keyboard stays in the list", async () => {
  const user = userEvent.setup();
  show();
  const first = () => within(screen.getAllByRole("article")[0]);
  await screen.findAllByRole("article");
  await user.click(first().getByRole("button", { name: "Delete" }));
  expect(first().getByRole("group", { name: "Delete this note?" })).toBeInTheDocument();
  expect(first().getByRole("button", { name: "Cancel" })).toHaveFocus();
  await user.keyboard("{Enter}");
  expect(first().getByRole("button", { name: "Delete" })).toHaveFocus();
  expect(writes).toEqual([]);

  await user.click(first().getByRole("button", { name: "Delete" }));
  refuse = { status: 500 };
  await user.click(first().getByRole("button", { name: "Delete" }));
  expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't delete the note. Try again.");
  refuse = null;
  await user.click(first().getByRole("button", { name: "Delete" }));

  await waitFor(() => expect(screen.getAllByRole("article")).toHaveLength(1));
  expect(writes.at(-1)).toEqual({ method: "DELETE", path: "clients/c1/notes/n2", body: null });
  expect(screen.getByRole("status")).toHaveTextContent("Note deleted.");
  expect(document.activeElement).toContainElement(screen.getByRole("list"));
});

it("loads twenty at a time, each note once", async () => {
  const user = userEvent.setup();
  notes = Array.from({ length: 23 }, (_, i) => note(`n${23 - i}`));
  show();
  expect(await items()).toHaveLength(20);
  await user.click(screen.getByRole("button", { name: "Load older notes" }));
  await waitFor(() => expect(screen.getAllByRole("article")).toHaveLength(23));
  expect(screen.queryByRole("button", { name: "Load older notes" })).not.toBeInTheDocument();
});

it("an artist whose client this isn't reads who does see notes, and has no field", async () => {
  status = 404;
  show();
  expect(await screen.findByText("Team notes are shown to the client's artist and the studio owner.")).toBeInTheDocument();
  expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
});

it("says when the notes can't be loaded, and tries again", async () => {
  const user = userEvent.setup();
  status = 500;
  show();
  expect(await screen.findByText("Couldn't load the notes.")).toBeInTheDocument();
  status = 200;
  await user.click(screen.getByRole("button", { name: "Try again" }));
  expect(await items()).toHaveLength(2);
});

describe("asked for from elsewhere on the page", () => {
  it("takes the cursor each time, and not without being asked", async () => {
    const { again } = show();
    await screen.findAllByRole("article");
    expect(field()).not.toHaveFocus();
    again({ asks: 1 });
    expect(field()).toHaveFocus();
    field().blur();
    again({ asks: 2 });
    expect(field()).toHaveFocus();
  });

  it("while the client's data is being deleted there is no field", async () => {
    notes = [];
    show({ canAdd: false });
    expect(await screen.findByText("No notes yet.")).toBeInTheDocument();
    expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
  });
});
