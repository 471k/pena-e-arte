// Split out from CategoryTabs.tsx because that file's component export trips
// react-refresh/only-export-components when mixed with this non-component export
// (see conductReportFormat.ts for the same precedent in this codebase).

// Keep in sync with PortfolioImageCategory.cs constants on the backend. One name per thing everywhere: Discover's
// "Show" row, an artist's page and the photo's own badge all read these (DISCOVER-FIXES D9).
export const CATEGORIES: ReadonlyArray<{ value: string; label: string }> = [
  { value: "",       label: "All work"        },
  { value: "fresh",  label: "Fresh"           },
  { value: "healed", label: "Healed"          },
  { value: "design", label: "Flash & designs" },
];
