// Times and days in Messages follow the reader's own clock (MESSAGES-PAGE, M6); only appointment labels keep the
// studio's time (appointmentLabel.ts). `now` is always passed in, so midnight is a render and not a reload.

const format = (date: Date, options: Intl.DateTimeFormatOptions): string => date.toLocaleDateString("en-GB", options);

/** The reader's calendar day, as a key: two messages share a day line when their keys are equal. */
export function dayKey(date: Date): string {
  return `${date.getFullYear()}-${date.getMonth() + 1}-${date.getDate()}`;
}

/** "14:05" */
export function messageTime(iso: string): string {
  return new Date(iso).toLocaleTimeString("en-GB", { hour: "2-digit", minute: "2-digit" });
}

/** The line between days: "Today", "Yesterday", "Monday 21 December", with the year when it isn't this year. */
export function dayHeading(date: Date, now: Date): string {
  if (dayKey(date) === dayKey(now)) return "Today";
  if (dayKey(date) === dayKey(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1))) return "Yesterday";
  const day = `${format(date, { weekday: "long" })} ${date.getDate()} ${format(date, { month: "long" })}`;
  return date.getFullYear() === now.getFullYear() ? day : `${day} ${date.getFullYear()}`;
}

/** A conversation row's date: the time for today, else "21 Dec", with the year when it isn't this year. */
export function rowDate(iso: string, now: Date): string {
  const date = new Date(iso);
  if (dayKey(date) === dayKey(now)) return messageTime(iso);
  return format(date, {
    day: "numeric", month: "short", ...(date.getFullYear() === now.getFullYear() ? {} : { year: "numeric" as const }),
  });
}
