import type { FlashDesignHandoff } from "../flashDesignHandoff";

/** Which flash design this booking is for, above either booking form. */
export function FlashDesignNotice({ design }: { design: FlashDesignHandoff }) {
  return (
    <div className="flex items-center gap-3 rounded-md border border-border/40 bg-muted/20 p-2 in-data-client-page:border-rule in-data-client-page:bg-card in-data-client-page:p-3">
      {design.imageUrl && (
        <img
          src={design.imageUrl}
          alt=""
          aria-hidden="true"
          className="h-10 w-10 rounded object-cover shrink-0 in-data-client-page:h-14 in-data-client-page:w-14"
        />
      )}
      <p className="min-w-0 text-xs in-data-client-page:text-base in-data-client-page:[overflow-wrap:anywhere]">
        Booking flash design: <span className="font-medium">{design.title}</span>
      </p>
    </div>
  );
}
