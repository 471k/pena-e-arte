import { describe, it, expect, beforeAll, afterAll, afterEach } from "vitest";
import { useState, type ReactElement } from "react";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Routes, Route, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import { publicApi, type ArtistSuggestion } from "@/features/public/publicApi";
import { SearchField } from "../SearchField";
import { joinSearchText, parseSearchQuery, type SearchParts } from "../parseSearchQuery";
import type { ChipKind } from "../searchCopy";

// REDESIGN-INK P2.2 / P2.3: the one search field as an ARIA 1.2 combobox with its suggestions and chips.

const API = "http://localhost/api/v1/public";

let artists: ArtistSuggestion[] = [];
const asked: string[] = [];
const server = setupServer(
  http.get(`${API}/search/suggestions`, ({ request }) => {
    asked.push(new URL(request.url).searchParams.get("q") ?? "");
    return HttpResponse.json({ artists });
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  artists = [];
  asked.length = 0;
});
afterAll(() => server.close());

function artist(name: string, slug: string, specializations: string[] = ["blackwork", "realism"]): ArtistSuggestion {
  return { name, slug, studioName: "Studio Hije", city: "Durrës", specializations };
}

let searched: SearchParts[] = [];

function Harness({ placement }: { placement?: "overlay" | "inline" }): ReactElement {
  const [text, setText] = useState<string>("");
  const parts: SearchParts = parseSearchQuery(text);
  return (
    <form role="search" onSubmit={(e) => { e.preventDefault(); searched.push({ style: parts.style, city: parts.city, rest: parts.rest }); }}>
      <SearchField
        text={text}
        onTextChange={setText}
        parts={parts}
        onSearch={(p) => searched.push(p)}
        onRemovePart={(kind: ChipKind) => setText(joinSearchText({ ...parts, [kind]: kind === "rest" ? "" : null }))}
        listPlacement={placement}
        decoration={<div data-testid="decoration" />}
      />
      <button type="submit">Go</button>
    </form>
  );
}

function Where(): ReactElement {
  const location = useLocation();
  return <p data-testid="where">{location.pathname}</p>;
}

function renderField(placement?: "overlay" | "inline") {
  searched = [];
  const store = configureStore({
    reducer: { [publicApi.reducerPath]: publicApi.reducer },
    middleware: (gd) => gd().concat(publicApi.middleware),
  });
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/"]}>
        <Routes>
          <Route path="/" element={<Harness placement={placement} />} />
          <Route path="/artist/:slug" element={<Where />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

function field(): HTMLElement {
  return screen.getByRole("combobox", { name: "Search styles, artists or cities" });
}

describe("SearchField (REDESIGN-INK P2)", () => {
  it("is a combobox: list autocomplete, controls its listbox, closed until there is text", async () => {
    const user = userEvent.setup();
    renderField();
    const input = field();
    expect(input).toHaveAttribute("aria-autocomplete", "list");
    expect(input).toHaveAttribute("aria-expanded", "false");
    const listbox = document.getElementById(input.getAttribute("aria-controls")!)!;
    expect(listbox).toHaveAttribute("role", "listbox");
    expect(listbox).not.toBeVisible();

    await user.type(input, "blackwork");
    expect(input).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByRole("listbox", { name: "Suggestions" })).toBeVisible();
  });

  it("offers the full search first, then the style alone and the city alone", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "blackwork in Durrës");
    const options = within(screen.getByRole("listbox")).getAllByRole("option");
    expect(options.map((o) => o.textContent)).toEqual([
      "Blackwork in DurrësSearch with both",
      "BlackworkEvery city",
      "DurrësEvery style",
    ]);
  });

  it("asks for artists by the words left over, after a pause, and shows at most three", async () => {
    artists = [artist("Ardit Hoxha", "ardit"), artist("Klea Toska", "klea", ["fineline"]), artist("A3", "a3"), artist("A4", "a4")];
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "blackwork ardit");
    const listbox = screen.getByRole("listbox");
    await waitFor(() => expect(within(listbox).getByRole("option", { name: /Ardit Hoxha/ })).toBeInTheDocument());
    // Only the words, once (the style stays out of the request); never a request per keystroke.
    expect(asked).toEqual(["ardit"]);
    const names = within(listbox).getAllByRole("option").map((o) => o.textContent);
    expect(names).toEqual([
      "Blackwork: \u201cardit\u201dSearch",
      "Ardit HoxhaBlackwork, Realism \u00b7 Studio Hije, Durrës",
      "Klea ToskaFineline \u00b7 Studio Hije, Durrës",
      "A3Blackwork, Realism \u00b7 Studio Hije, Durrës",
      "BlackworkEvery city",
    ]);
  });

  it("never asks with fewer than two characters of words", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "blackwork a");
    await new Promise((r) => setTimeout(r, 400));
    expect(asked).toEqual([]);
  });

  it("moves with ↑/↓ (aria-activedescendant), picks with Enter, closes with Esc", async () => {
    const user = userEvent.setup();
    renderField();
    const input = field();
    await user.type(input, "japonez Elbasan");
    await user.keyboard("{ArrowDown}");
    const first = within(screen.getByRole("listbox")).getAllByRole("option")[0];
    expect(input).toHaveAttribute("aria-activedescendant", first.id);
    expect(first).toHaveAttribute("aria-selected", "true");
    await user.keyboard("{ArrowDown}{ArrowDown}{ArrowDown}");
    // Wraps from the last option back to the first.
    expect(input).toHaveAttribute("aria-activedescendant", first.id);
    await user.keyboard("{ArrowUp}");
    const last = within(screen.getByRole("listbox")).getAllByRole("option").at(-1)!;
    expect(input).toHaveAttribute("aria-activedescendant", last.id);

    await user.keyboard("{Enter}");
    expect(searched).toEqual([{ style: null, city: "Elbasan", rest: "" }]);
    expect(input).toHaveAttribute("aria-expanded", "false");
    expect(input).not.toHaveAttribute("aria-activedescendant");

    await user.type(input, " ");
    expect(input).toHaveAttribute("aria-expanded", "true");
    await user.keyboard("{Escape}");
    expect(input).toHaveAttribute("aria-expanded", "false");
    expect(input).toHaveValue("japonez Elbasan ");
  });

  it("submits the typed text with Enter when no suggestion is active", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "realizëm afër Shkodrës{Enter}");
    expect(searched).toEqual([{ style: "realism", city: "Shkodër", rest: "" }]);
  });

  it("opens an artist's page when an artist is picked", async () => {
    artists = [artist("Ardit Hoxha", "ardit-hoxha")];
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "ardit");
    await user.click(await screen.findByRole("option", { name: /Ardit Hoxha/ }));
    expect(screen.getByTestId("where")).toHaveTextContent("/artist/ardit-hoxha");
  });

  it("leaves with Tab, closing the list", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "blackwork");
    await user.tab();
    expect(field()).toHaveAttribute("aria-expanded", "false");
  });

  it("names every chip's button for what it removes", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(field(), "Neo traditional rose near Korça");
    const chips = screen.getByRole("list", { name: "Understood as" });
    expect(within(chips).getAllByRole("button").map((b) => b.getAttribute("aria-label")))
      .toEqual(["Remove style: Neo-Traditional", "Remove city: Korçë", "Remove words: rose"]);
    await user.click(within(chips).getByRole("button", { name: "Remove style: Neo-Traditional" }));
    expect(field()).toHaveValue("rose in Korçë");
  });
});

describe("SearchField — where the list goes (REDESIGN-INK-RELAND R4)", () => {
  it("overlay (the default, Discover): the list floats inside the input's box, before the decoration", async () => {
    const user = userEvent.setup();
    renderField();
    await user.type(screen.getByRole("combobox"), "blackwork near Durrës");
    const list = await screen.findByRole("listbox");
    expect(list).toHaveClass("absolute", "top-full", "z-30");
    expect(list.parentElement).toContainElement(screen.getByRole("combobox"));
    expect(list.compareDocumentPosition(screen.getByTestId("decoration")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("inline (Home): the list comes after the decoration, in the flow, so it pushes what follows down", async () => {
    const user = userEvent.setup();
    renderField("inline");
    await user.type(screen.getByRole("combobox"), "blackwork near Durrës");
    const list = await screen.findByRole("listbox");
    expect(list.className).not.toMatch(/\babsolute\b/);
    expect(list).toHaveClass("relative", "mt-3");
    expect(screen.getByTestId("decoration").compareDocumentPosition(list) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    // ...and before the chips, which it pushes down with the rest.
    expect(list.compareDocumentPosition(screen.getByTestId("search-chips")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    // The combobox wiring is the same in both places.
    const box = screen.getByRole("combobox");
    expect(box).toHaveAttribute("aria-controls", list.id);
    expect(box).toHaveAttribute("aria-expanded", "true");
  });
});
