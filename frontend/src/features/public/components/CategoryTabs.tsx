// The "Show" row: the category filter of Discover's feed (PortfolioFeed.tsx) and of an artist's own page
// (ArtistPortfolioPage.tsx).

import type { ReactElement } from "react";
import { CATEGORIES } from "./categoryConstants";
import { FilterChips } from "./FilterChips";
import { FILTER_SHOW } from "../discoverCopy";

interface CategoryTabsProps {
  activeCategory: string;
  onChange:       (category: string) => void;
  categories?:    ReadonlyArray<{ value: string; label: string }>;
  className?:     string;
}

export function CategoryTabs({ activeCategory, onChange, categories = CATEGORIES, className }: CategoryTabsProps): ReactElement {
  return <FilterChips label={FILTER_SHOW} options={categories} value={activeCategory} onChange={onChange} className={className} />;
}
