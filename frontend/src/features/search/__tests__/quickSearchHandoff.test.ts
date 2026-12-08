import { describe, it, expect, beforeEach } from "vitest";
import { handOverSearch, readSearchHandoff, resetSearchHandoff } from "../quickSearchHandoff";

// The quick search's "See all N" row hands its text to a list page. The text is a person's name on the clients
// list, so it stays in memory: the navigation carries a ticket and nothing else.

describe("quickSearchHandoff", () => {
  beforeEach(() => resetSearchHandoff());

  it("the router state it returns holds a ticket and never the text", () => {
    const state = handOverSearch("/clients", "Ana Kola");

    expect(Object.keys(state)).toEqual(["searchHandoff"]);
    expect(JSON.stringify(state)).not.toMatch(/ana|kola/i);
  });

  it("the list it was meant for reads the text back with that state, as often as it renders", () => {
    const state = handOverSearch("/clients", "Ana Kola");

    expect(readSearchHandoff("/clients", state)).toEqual({ ticket: state.searchHandoff, text: "Ana Kola" });
    expect(readSearchHandoff("/clients", state)).toEqual({ ticket: state.searchHandoff, text: "Ana Kola" });
  });

  it("another list gets nothing", () => {
    const state = handOverSearch("/clients", "Ana Kola");

    expect(readSearchHandoff("/platform/studios", state)).toBeNull();
  });

  it("a navigation without the ticket gets nothing: the sidebar's own link opens the plain list", () => {
    handOverSearch("/clients", "Ana Kola");

    expect(readSearchHandoff("/clients", null)).toBeNull();
    expect(readSearchHandoff("/clients", undefined)).toBeNull();
    expect(readSearchHandoff("/clients", { listSearch: "?status=Active" })).toBeNull();
    expect(readSearchHandoff("/clients", "search-1")).toBeNull();
  });

  it("every handover has its own ticket, and only the newest one is kept", () => {
    const first = handOverSearch("/clients", "Ana");
    const second = handOverSearch("/clients", "Ana");

    expect(second.searchHandoff).not.toBe(first.searchHandoff);
    expect(readSearchHandoff("/clients", first)).toBeNull();
    expect(readSearchHandoff("/clients", second)?.text).toBe("Ana");
  });

  it("a ticket from before a reload finds nothing: memory is gone, and the list opens unfiltered", () => {
    const state = handOverSearch("/clients", "Ana Kola");
    resetSearchHandoff();

    expect(readSearchHandoff("/clients", state)).toBeNull();
  });
});
