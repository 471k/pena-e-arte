import { useState, type ReactNode } from "react";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import {
  AlertDialog, AlertDialogContent, AlertDialogDescription, AlertDialogTitle, AlertDialogTrigger,
} from "@/shared/components/ui/alert-dialog";
import { Dialog, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from "@/shared/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/shared/components/ui/dropdown-menu";
import { Sheet, SheetContent, SheetDescription, SheetTitle, SheetTrigger } from "@/shared/components/ui/sheet";

// DIALOG-FOCUS (23 Dec 2026): after closing a dialog the keyboard is back where it was, for each of the three components.

const KINDS = [
  { name: "Dialog", role: "dialog", Root: Dialog, Trigger: DialogTrigger, Content: DialogContent, Title: DialogTitle, Description: DialogDescription },
  { name: "AlertDialog", role: "alertdialog", Root: AlertDialog, Trigger: AlertDialogTrigger, Content: AlertDialogContent, Title: AlertDialogTitle, Description: AlertDialogDescription },
  { name: "Sheet", role: "dialog", Root: Sheet, Trigger: SheetTrigger, Content: SheetContent, Title: SheetTitle, Description: SheetDescription },
] as const;

interface FromStateProps {
  /** The page around it: gets the function that opens the dialog. */
  page: (open: () => void) => ReactNode;
  onOk?: () => void;
  onCloseAutoFocus?: (event: Event) => void;
}

describe.each(KINDS)("$name gives the focus back", ({ role, Root, Trigger, Content, Title, Description }) => {
  function FromState({ page, onOk, onCloseAutoFocus }: FromStateProps) {
    const [open, setOpen] = useState(false);
    return (
      <main>
        <h1>Clients</h1>
        {page(() => setOpen(true))}
        <Root open={open} onOpenChange={setOpen}>
          <Content onCloseAutoFocus={onCloseAutoFocus}>
            <Title>Sure?</Title>
            <Description>Read this first.</Description>
            <button onClick={() => { onOk?.(); setOpen(false); }}>OK</button>
          </Content>
        </Root>
      </main>
    );
  }

  it("to the button that opened it from state", async () => {
    const user = userEvent.setup();
    render(<FromState page={(open) => <button onClick={open}>Delete</button>} />);
    for (let time = 0; time < 2; time++) {
      await user.click(screen.getByRole("button", { name: "Delete" }));
      await screen.findByRole(role);
      await user.keyboard("{Escape}");
      await waitFor(() => expect(screen.getByRole("button", { name: "Delete" })).toHaveFocus());
    }
  });

  it("to the menu's button when an item of a menu opened it", async () => {
    const user = userEvent.setup();
    render(
      <FromState page={(open) => (
        <DropdownMenu>
          <DropdownMenuTrigger>More actions</DropdownMenuTrigger>
          <DropdownMenuContent><DropdownMenuItem onSelect={open}>Delete</DropdownMenuItem></DropdownMenuContent>
        </DropdownMenu>
      )} />,
    );
    await user.tab();
    await user.keyboard("{Enter}");
    await screen.findByRole("menuitem", { name: "Delete" });
    await user.keyboard("{Enter}");
    await screen.findByRole(role);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.getByRole("button", { name: "More actions" })).toHaveFocus());
  });

  function Row({ after }: { after: "gone" | "off" }) {
    const [done, setDone] = useState(false);
    return (
      <FromState
        onOk={() => setDone(true)}
        page={(open) => (done && after === "gone" ? null : <button disabled={done} onClick={open}>Delete</button>)}
      />
    );
  }

  it.each(["gone", "off"] as const)("to the page's heading when that button is %s, without scrolling there", async (after) => {
    const user = userEvent.setup();
    render(<Row after={after} />);
    const heading = screen.getByRole("heading", { name: "Clients" });
    const focus = vi.spyOn(heading, "focus");
    await user.click(screen.getByRole("button", { name: "Delete" }));
    await user.click(await screen.findByRole("button", { name: "OK" }));
    await waitFor(() => expect(heading).toHaveFocus());
    expect(focus).toHaveBeenCalledWith({ preventScroll: true });
  });

  it("to its own Trigger, also when a click didn't focus it (Safari)", async () => {
    const user = userEvent.setup();
    render(
      <main>
        <h1>Clients</h1>
        <Root>
          <Trigger onClick={(e) => e.currentTarget.blur()}>Delete</Trigger>
          <Content><Title>Sure?</Title><Description>Read this first.</Description></Content>
        </Root>
      </main>,
    );
    await user.click(screen.getByRole("button", { name: "Delete" }));
    await screen.findByRole(role);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.getByRole("button", { name: "Delete" })).toHaveFocus());
  });

  it("not when the dialog sends it somewhere itself", async () => {
    const user = userEvent.setup();
    render(
      <FromState
        onCloseAutoFocus={(event) => { event.preventDefault(); screen.getByLabelText("Message").focus(); }}
        page={(open) => <><button onClick={open}>Delete</button><input aria-label="Message" /></>}
      />,
    );
    await user.click(screen.getByRole("button", { name: "Delete" }));
    await screen.findByRole(role);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.getByLabelText("Message")).toHaveFocus());
  });

  it("a page that took the focus while it closed keeps it", async () => {
    const user = userEvent.setup();
    render(
      <FromState
        onCloseAutoFocus={() => screen.getByLabelText("Message").focus()}
        page={(open) => <><button onClick={open}>Delete</button><input aria-label="Message" /></>}
      />,
    );
    await user.click(screen.getByRole("button", { name: "Delete" }));
    await screen.findByRole(role);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole(role)).not.toBeInTheDocument());
    await waitFor(() => expect(screen.getByLabelText("Message")).toHaveFocus());
  });
});
