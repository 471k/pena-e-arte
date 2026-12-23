import { BodyMap } from "@/features/clients/components/BodyMap";

interface DesiredPlacementFieldProps {
  locations: string[];
  onChange:  (locations: string[]) => void;
}

/** BodyMap reused for "where do you want this tattoo", scoped to this booking rather than the client's tattoo history
 *  (Decision #7). It names its own group (C10): a fieldset whose legend is the question. One side at a time. */
export function DesiredPlacementField({ locations, onChange }: DesiredPlacementFieldProps) {
  return <BodyMap locations={locations} onChange={onChange} legend="Where on your body?" perspective="self" oneSide />;
}
