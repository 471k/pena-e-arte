import type { ReactNode } from "react";
import { Link } from "react-router-dom";
import {
  ChevronDown, CircleHelp, CreditCard, Laptop, Lock, LogOut, Mail, MessageSquareMore, MonitorSmartphone, Moon, Settings, Sun,
  UserRound,
} from "lucide-react";
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem,
  DropdownMenuSeparator, DropdownMenuTrigger,
} from "@/shared/components/ui/dropdown-menu";
import { useColorScheme, type ColorSchemeChoice } from "@/shared/theme/colorScheme";
import { useAppSelector } from "@/app/hooks";
import { useGetPlansQuery, useGetSubscriptionQuery } from "@/features/billing/billingApi";
import { useGetMyArtistQuery } from "@/features/artists/artistsApi";
import type { SubscriptionResponse } from "@/features/billing/billing.types";
import { UserChip } from "./UserChip";
import { useUserChipText } from "./useUserChipText";
import { useAccountMenuActions } from "./accountMenuActions";

/**
 * The account menu, shared by every signed-in role (OWNER-DASHBOARD 2.8, D5). Radix's menu: arrow keys, Home/End,
 * Escape closes it and gives focus back to the chip. Top to bottom: who you are; where you are (the owner's box adds
 * the plan, with Upgrade on Free or a trial); your profile; the owner's studio pages; help, feedback; the account's
 * own pages; Log out last. An item whose page doesn't exist for that role is left out, never built.
 *
 * `context`: which studio and role (S08), passed by the studio layouts. The menu exists at every width and text size,
 * so it is where that line is always reachable. `compact`: the folded header (useHeaderFold) shows the avatar alone.
 */

const ITEM = "min-h-10 gap-3 px-3 text-foreground [&_svg]:size-[18px] [&_svg]:shrink-0 [&_svg]:text-muted-foreground";

function daysLeft(iso: string | null): number {
  if (!iso) return 0;
  return Math.max(0, Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000));
}

/** The plan line: the plan's name from the owner's catalogue and the subscription's status, read from data the
 *  dashboard already loads. While either is missing, the status alone. */
function planLine(sub: SubscriptionResponse, planName: string | null): string {
  const status =
    sub.status === "Trialing" ? `Trial: ${daysLeft(sub.trialExpiresAt ?? sub.currentPeriodEnd)} days left`
    : sub.status === "PastDue" ? "Payment failed"
    : sub.status === "GracePeriod" ? "Read-only"
    : sub.status === "Cancelled" ? "Cancelled"
    : "Active";
  return planName ? `${planName} · ${status}` : status;
}

function OwnerStudioBox({ context }: { context?: ReactNode }) {
  const { data: sub } = useGetSubscriptionQuery();
  const { data: plans } = useGetPlansQuery();
  const planName = sub?.planId ? plans?.find((p) => p.id === sub.planId)?.name ?? null : null;
  const isFree = planName !== null && planName.toLowerCase() === "free";
  const upgrade = sub !== undefined && (sub.status === "Trialing" || isFree);
  return (
    <div className="mx-1 my-1 rounded-md border bg-muted/40 px-3 py-2" data-testid="account-menu-studio">
      {context}
      {sub && <p className="mt-0.5 text-sm text-muted-foreground" data-testid="account-menu-plan">{planLine(sub, planName)}</p>}
      {upgrade && (
        <DropdownMenuItem asChild className="mt-1 min-h-10 px-0 font-medium text-link underline underline-offset-2 focus:bg-transparent">
          <Link to="/billing/subscribe">Upgrade</Link>
        </DropdownMenuItem>
      )}
    </div>
  );
}

const THEMES: { value: ColorSchemeChoice; label: string; icon: typeof Sun }[] = [
  { value: "device", label: "Device", icon: Laptop },
  { value: "light", label: "Light", icon: Sun },
  { value: "dark", label: "Dark", icon: Moon },
];

const isChoice = (v: string): v is ColorSchemeChoice => THEMES.some((t) => t.value === v);

/** OWNER-DASHBOARD 3.4: Device / Light / Dark, every role. Picking applies at once and is remembered in this browser;
 *  the menu stays open so the change and the moved check are seen. */
function ThemeChoice() {
  const { choice, setChoice } = useColorScheme();
  return (
    <>
      <DropdownMenuLabel id="account-menu-theme" className="px-3 pt-2 text-muted-foreground">Theme</DropdownMenuLabel>
      <DropdownMenuRadioGroup
        aria-labelledby="account-menu-theme"
        value={choice}
        onValueChange={(v) => { if (isChoice(v)) setChoice(v); }}
      >
        {THEMES.map(({ value, label, icon: Icon }) => (
          <DropdownMenuRadioItem
            key={value}
            value={value}
            className={`${ITEM} pr-9`}
            onSelect={(e) => e.preventDefault()}
          >
            <Icon aria-hidden="true" />{label}
          </DropdownMenuRadioItem>
        ))}
      </DropdownMenuRadioGroup>
    </>
  );
}

/** An artist's own page (their portfolio and profile). Only mounted for the artist role. */
function ArtistProfileItem() {
  const { data: me } = useGetMyArtistQuery();
  if (!me) return null;
  return (
    <DropdownMenuItem asChild className={ITEM}>
      <Link to={`/artists/${me.id}`}><UserRound aria-hidden="true" />Your profile</Link>
    </DropdownMenuItem>
  );
}

export function UserMenu({ onLogout, context, compact = false }: { onLogout: () => void; context?: ReactNode; compact?: boolean }) {
  const role = useAppSelector((s) => s.auth.role);
  const user = useAppSelector((s) => s.auth.user);
  const { openHelp, onFeedback } = useAccountMenuActions();
  // WCAG 2.5.3: the chip shows the name and role, so the name says them first, in that order, then what the button
  // opens. "User menu" alone left out every word on the button. While the user loads there is no visible text.
  const chipText = useUserChipText();
  const accessibleName = chipText ? `${chipText.displayName}, ${chipText.roleLabel}, user menu` : "User menu";

  return (
    <DropdownMenu modal={false}>
      <DropdownMenuTrigger asChild>
        <button
          type="button"
          aria-label={accessibleName}
          className="flex items-center gap-[4px] rounded-md px-[8px] py-1.5 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
        >
          <UserChip compact={compact} />
          {/* The padding, gap and this decorative chevron are px so 200% text does not double them: together with the
              header's own px spacing that keeps this menu on a 320px screen (they were 32px of its 68px overflow). */}
          <ChevronDown aria-hidden="true" className="size-[12px] text-muted-foreground/70" />
        </button>
      </DropdownMenuTrigger>
      {/* max-w keeps the open menu on screen at 320px and 200% text. bg-popover is After Hours' surface; shadow-xl
          shows on the dark canvas too. */}
      <DropdownMenuContent
        align="end"
        className="w-72 max-w-[calc(100vw-32px)] bg-popover py-1 shadow-xl"
        data-testid="account-menu"
      >
        {user && (
          <div className="px-3 py-2" data-testid="account-menu-identity">
            <p className="font-medium text-foreground [overflow-wrap:anywhere]">{user.name ?? user.email.split("@")[0]}</p>
            <p className="text-sm text-muted-foreground [overflow-wrap:anywhere]">{user.email}</p>
          </div>
        )}
        {role === "owner"
          ? <OwnerStudioBox context={context} />
          : context && <div className="px-3 pb-2 empty:hidden">{context}</div>}
        <DropdownMenuSeparator />

        {role === "client" && (
          <DropdownMenuItem asChild className={ITEM}>
            <Link to="/clients/me"><UserRound aria-hidden="true" />Your profile</Link>
          </DropdownMenuItem>
        )}
        {role === "artist" && <ArtistProfileItem />}
        {role === "owner" && (
          <>
            <DropdownMenuItem asChild className={ITEM}>
              <Link to="/studios/me"><Settings aria-hidden="true" />Studio settings</Link>
            </DropdownMenuItem>
            <DropdownMenuItem asChild className={ITEM}>
              <Link to="/billing"><CreditCard aria-hidden="true" />Billing and plan</Link>
            </DropdownMenuItem>
          </>
        )}
        {openHelp && (
          <DropdownMenuItem className={ITEM} onSelect={openHelp}>
            <CircleHelp aria-hidden="true" />Help and guides
          </DropdownMenuItem>
        )}
        {onFeedback && (
          <DropdownMenuItem className={ITEM} onSelect={onFeedback}>
            <MessageSquareMore aria-hidden="true" />Send feedback
          </DropdownMenuItem>
        )}
        <DropdownMenuSeparator />
        <ThemeChoice />
        <DropdownMenuSeparator />

        <DropdownMenuItem asChild className={ITEM}>
          <Link to="/account/change-password"><Lock aria-hidden="true" />Change password</Link>
        </DropdownMenuItem>
        <DropdownMenuItem asChild className={ITEM}>
          <Link to="/account/change-email"><Mail aria-hidden="true" />Change email</Link>
        </DropdownMenuItem>
        <DropdownMenuItem asChild className={ITEM}>
          <Link to="/account/devices"><MonitorSmartphone aria-hidden="true" />Signed-in devices</Link>
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem className={ITEM} onSelect={onLogout}>
          <LogOut aria-hidden="true" />Log out
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
