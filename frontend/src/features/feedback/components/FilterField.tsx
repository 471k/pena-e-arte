import type { ReactElement } from "react";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";

interface FilterFieldProps {
  id:       string;
  label:    string;
  value:    string;
  onChange: (value: string) => void;
}

export function FilterSelect({ id, label, value, onChange, options }: FilterFieldProps & { options: [value: string, words: string][] }): ReactElement {
  return (
    <div className="space-y-1">
      <Label htmlFor={id} className="text-xs">{label}</Label>
      <select
        id={id} value={value} onChange={(e) => onChange(e.target.value)}
        className="h-10 w-full rounded-md border border-input bg-background px-2 text-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
      >
        {options.map(([option, words]) => <option key={option} value={option}>{words}</option>)}
      </select>
    </div>
  );
}

export function FilterDate({ id, label, value, onChange }: FilterFieldProps): ReactElement {
  return (
    <div className="space-y-1">
      <Label htmlFor={id} className="text-xs">{label}</Label>
      <Input id={id} type="date" value={value} onChange={(e) => onChange(e.target.value)} className="h-10 text-sm" />
    </div>
  );
}
