# Home page and UI art (product images)

Drawn on 18 Dec 2026 by Claude Desktop for TattooOS (REDESIGN-INK, decision D3). These are **product images**, kept
apart from the brand package: nothing here is part of `frontend/public/brand/`, and brand master 1.0.0 stays as it is.
The drawing scripts (cairo + a stipple program) live outside the repo, in the design handoff folder.

| File | What it is | Where it is used |
|---|---|---|
| `cartridge-cutout-800.webp`, `cartridge-cutout-1254.webp` | The engraved cartridge from `engraved-plate-*.webp`, cut out of its dark square (transparent background). **The needle tip sits at x = 16.27 %, y = 78.63 % of the image.** | Home hero: the needle tip lands on the end of the search line |
| `flash/<style>-480.webp`, `flash/<style>-900.webp` | One original flash drawing per style (ink on a transparent ground, drawn for the ivory `#F5F1E8` tile). The file names are the `TATTOO_STYLE_OPTIONS` values. | Home "Browse by style" tiles; Discover's "no results" state (P2) |
| `how/stencil|line|shade-640.webp`, `-1280.webp` (1280x1200) | The three "How booking works" moths: ivory lines with violet accents, transparent, drawn for the ink ground | Home "How booking works" |
| `engraved-plate-480|800|1254.webp` | The framed plate the home hero used until REDESIGN-INK | No page uses it now; `e2e/helpers.ts` still serves one as a mock portfolio photo |
| `../ui/dotwork-ivory.webp`, `../ui/dotwork-ink.webp` (1000x160, shown at 500x80 CSS px) | Dotwork texture, light at the top and dense at the bottom: ivory dots for dark grounds, ink dots for light grounds | The "Completed" appointment shape (owner dashboard, artist Today) |

Every use is decorative (`alt=""`): the words next to each image carry the meaning.
