import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { UNREADABLE_IMAGE_MESSAGE } from "@/shared/uploads/prepareImage";
import { PictureEditor } from "../components/PictureEditor";
import { fakePictures, pictureFile, type FakePictures } from "./fakePictures";

let fake: FakePictures;
const onDone = vi.fn<(url: string) => void>();
const onClose = vi.fn<() => void>();

beforeEach(() => {
  fake = fakePictures();
  // The picture is 200 by 100 on the screen, so one pixel there is five in the file.
  vi.spyOn(Element.prototype, "getBoundingClientRect").mockReturnValue(new DOMRect(0, 0, 200, 100));
});
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); onDone.mockReset(); onClose.mockReset(); });

function open(): UserEvent {
  render(<PictureEditor picture={{ file: pictureFile(), url: "blob:picked" }} onDone={onDone} onClose={onClose} />);
  return userEvent.setup();
}
const stage = () => screen.getByRole("application", { name: "Your picture" });
const covers = () => within(stage()).queryAllByRole("button");
const places = () => covers().map(({ style: { left, top, width, height } }) => [left, top, width, height].map((v) => Math.round(parseFloat(v))));
const box = () => screen.getByRole("checkbox", { name: "I've covered names, contact details and anything private" });
const done = () => screen.getByRole("button", { name: "Add picture" });

function drag(from: [number, number], to: [number, number], on: Element = stage()): void {
  const at = ([clientX, clientY]: [number, number]) => ({ clientX, clientY, button: 0, isPrimary: true, pointerId: 1 });
  fireEvent.pointerDown(on, at(from));
  fireEvent.pointerMove(on, at(to));
  fireEvent.pointerUp(on, at(to));
}

describe("with the keyboard", () => {
  it("N adds a cover, and the focus goes to it", async () => {
    const user = open();
    expect(stage()).toHaveFocus();
    await user.keyboard("n");
    expect(places()).toEqual([[35, 47, 30, 6]]);
    expect(screen.getByRole("button", { name: "Cover 1 of 1" })).toHaveFocus();
    expect(screen.getByRole("status")).toHaveTextContent("Cover added");
  });

  it("the arrows move it, and say where it is now", async () => {
    const user = open();
    await user.keyboard("n{ArrowRight}{ArrowRight}{ArrowDown}");
    expect(places()).toEqual([[39, 49, 30, 6]]);
    await user.keyboard("{ArrowLeft}{ArrowUp}{ArrowUp}");
    expect(places()).toEqual([[37, 45, 30, 6]]);
    expect(screen.getByRole("status")).toHaveTextContent("Cover 1: 37% from the left, 45% from the top, 30% wide, 6% high");
  });

  it("Shift and the arrows change its size", async () => {
    const user = open();
    await user.keyboard("n{Shift>}{ArrowRight}{ArrowRight}{ArrowDown}{/Shift}");
    expect(places()).toEqual([[35, 47, 34, 8]]);
    await user.keyboard("{Shift>}{ArrowLeft}{ArrowUp}{/Shift}");
    expect(places()).toEqual([[35, 47, 32, 6]]);
  });

  it.each(["{Delete}", "{Backspace}"])("%s removes it, and N works again from there", async (key) => {
    const user = open();
    await user.keyboard(`n${key}`);
    expect(covers()).toEqual([]);
    expect(stage()).toHaveFocus();
    await user.keyboard("n");
    expect(covers()).toHaveLength(1);
  });

  it("Tab goes to the next one", async () => {
    const user = open();
    await user.keyboard("nn");
    stage().focus();
    await user.tab();
    expect(screen.getByRole("button", { name: "Cover 1 of 2" })).toHaveFocus();
    await user.tab();
    expect(screen.getByRole("button", { name: "Cover 2 of 2" })).toHaveFocus();
    await user.keyboard("{Delete}");
    expect(places()).toEqual([[35, 47, 30, 6]]);
  });

  it("the letter N is only a key here, not in the rest of the dialog, and shortcuts of the browser stay its own", async () => {
    const user = open();
    box().focus();
    await user.keyboard("n");
    stage().focus();
    await user.keyboard("{Control>}n{/Control}");
    expect(covers()).toEqual([]);
  });
});

describe("with a mouse or a finger", () => {
  it("draws a cover over what is dragged, and a tap puts one there", () => {
    open();
    drag([20, 10], [120, 60]);
    expect(places()).toEqual([[10, 10, 50, 50]]);
    drag([160, 90], [161, 90]);
    expect(places()[1]).toEqual([65, 87, 30, 6]);
  });

  it("drags a cover somewhere else", () => {
    open();
    drag([20, 10], [60, 30]);
    drag([30, 20], [130, 50], covers()[0]);
    expect(places()).toEqual([[60, 40, 20, 20]]);
  });

  it("has a button for everything, so nobody has to drag", async () => {
    const user = open();
    for (const name of ["Bigger", "Smaller", "Remove"]) expect(screen.getByRole("button", { name })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "Add a cover" }));
    await user.click(screen.getByRole("button", { name: "Bigger" }));
    await user.click(screen.getByRole("button", { name: "Bigger" }));
    expect(places()).toEqual([[31, 43, 38, 14]]);
    await user.click(screen.getByRole("button", { name: "Smaller" }));
    expect(places()).toEqual([[33, 45, 34, 10]]);
    await user.click(screen.getByRole("button", { name: "Remove" }));
    expect(covers()).toEqual([]);
    expect(stage()).toHaveFocus();
    await user.click(screen.getByRole("button", { name: "Cover everything" }));
    expect(places()).toEqual([[0, 0, 100, 100]]);
  });
});

describe("the box above the button", () => {
  it("has to be ticked, and each change of the covers asks again", async () => {
    const user = open();
    expect(done()).toBeDisabled();
    await user.click(box());
    expect(done()).toBeEnabled();
    await user.click(screen.getByRole("button", { name: "Add a cover" }));
    expect(box()).not.toBeChecked();
    expect(done()).toBeDisabled();

    await user.click(box());
    drag([110, 50], [150, 50], covers()[0]);
    expect(done()).toBeDisabled();
    expect(onDone).not.toHaveBeenCalled();
  });

  it("hands over the picture drawn again with its covers, never the one that was picked", async () => {
    const user = open();
    drag([20, 10], [120, 60]);
    await user.click(box());
    await user.click(done());
    await waitFor(() => expect(onDone).toHaveBeenCalledOnce());
    expect(onDone).toHaveBeenCalledWith("blob:picture-1");
    expect(fake.painted).toEqual([[100, 50, 500, 250]]);
  });
});

it("Escape and Cancel leave it, a press beside it doesn't", async () => {
  const user = open();
  fireEvent.pointerDown(document.body);
  expect(onClose).not.toHaveBeenCalled();
  await user.click(screen.getByRole("button", { name: "Cancel" }));
  await user.keyboard("{Escape}");
  expect(onClose).toHaveBeenCalledTimes(2);
  expect(onDone).not.toHaveBeenCalled();
});

it("says when the picture can't be read, and nothing can be added then", async () => {
  const user = open();
  fireEvent.error(screen.getByRole("img", { name: "What you picked" }));
  expect(await screen.findByRole("alert")).toHaveTextContent(UNREADABLE_IMAGE_MESSAGE);
  await user.click(box());
  expect(done()).toBeDisabled();
});
