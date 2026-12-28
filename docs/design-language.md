# Prismedia design language

## The idea

Prismedia is a dark room full of coloured paper. Every kind of media owns one sheet of paper, and the prism fans all of them out. The interface is flat paper with a slight grain. Depth comes from shadow, never from glass, glow or gradients. The one soft picture is the mirror image behind the text of a detail header.

`/design-language` in a running app shows every paper, cut and control live.

## Principles

- **Colour names a kind.** A bright paper always means one kind of media. App state (selected, focused, primary) is cream or neutral, plus a shape.
- **Depth is a shadow.** A sheet that sits higher casts a longer shadow. Wells are sunken; the chosen item in a well is raised.
- **One geometry.** Every diagonal opens from the mark's steepest ray and turns in equal steps.
- **Artwork comes first.** Sheets frame the picture and stay off it. Colours are never sampled from artwork.
- **Things move like paper.** Sheets slide, lift, stack and settle. Nothing moves while it rests.
- **Phone first.** Desktop has more room for the same parts. Nothing depends on hover alone.

## The mark

The mark is a prism on its side, which is also a play button, cut into slices of equal area: coral, butter, green, sky and violet.

- `LogoMark` draws it. It uses five slices, four from 28 px down and three from 18 px down, so each colour stays readable.
- When restricted media is showing, the mark switches to warm papers. That is the only recolouring allowed.
- `PrismediaLoadingMark` stacks the slices while something loads.
- App icons place the mark on `surface-1`. The files are in `apps/web-svelte/static`, with the source in `brand/prismedia-mark.svg`.
- Do not crop it, outline it, or put it in a badge.

## Colour

### Neutral sheets

| Token | Value | Use |
| --- | --- | --- |
| `--color-bg` | `#121214` | The room, and sunken wells |
| `--color-surface-1` | `#19191c` | Panels, sidebar, dialogs |
| `--color-surface-2` | `#1f1f23` | Rows and cards on a panel |
| `--color-surface-3` | `#27272c` | Raised controls and the chosen item |
| `--color-surface-4` | `#313137` | The highest sheet |
| `--color-text-primary` | `#f7f2e7` | Cream ink, and the main action's paper |

Pure black is only for the stage behind a playing video, a photo or a comic page.

### Kind papers

Each paper has three tones. **Bright** names the kind on icons, progress and the visible edge of a cut. **Mid** and **deep** are the sheets behind it, and are dark enough for cream text.

| Paper | Kinds | Bright | Mid | Deep |
| --- | --- | --- | --- | --- |
| Coral | Movies | `#e76556` | `#814941` | `#512e29` |
| Amber | Series, seasons, episodes | `#eb8f52` | `#7d4e2f` | `#4e311f` |
| Butter | Videos | `#f4c358` | `#6f5721` | `#44371d` |
| Moss | Galleries | `#bdc66c` | `#5a6028` | `#393c20` |
| Green | Images and photos | `#7ac085` | `#3a6741` | `#26412a` |
| Teal | Books and authors | `#5abdb0` | `#126960` | `#11423c` |
| Sky | Comics | `#56aed9` | `#24627f` | `#193e50` |
| Blue | Albums and tracks | `#5f8dd9` | `#415b87` | `#293954` |
| Periwinkle | Artists | `#8d84d6` | `#595384` | `#383553` |
| Violet | Collections | `#b27ccd` | `#6b4d79` | `#43314c` |
| Pink | People | `#da7eb9` | `#794967` | `#4c2e41` |
| Rose | Studios | `#e3738b` | `#804752` | `#502d34` |
| Peach | Tags | `#e9a397` | `#814940` | `#512f29` |

The backend decides which kind has which paper (`EntityKindDefinition.Presentation.Paper`). Read it with `entityPaper(kind)` and put `paper.style` on the element. Everything inside then uses `--entity-accent` (bright), `--entity-mid` and `--entity-deep`. Never write a kind's colour by hand.

Red, yellow and green outcomes (`--color-error`, `--color-warning`, `--color-success`) always come with an icon or a word.

## Cuts

A stack always fills its space. Its rays start at the mark's 18.1° from vertical and turn in equal steps to 52°, with their feet spread along the bottom so they never meet in a point. The first sheet is bright and each one after it is deeper. `paperRays` has the geometry; `PaperCut` and `PaperFan` draw it.

| Where | What it shows |
| --- | --- |
| Detail header with a wide picture | None. The picture runs full width and fades into its own dark, blurred mirror image, which holds the poster, name and actions |
| Home hero with a wide picture | Rays on the title sheet below. The picture runs full width and is never cut or covered by paper |
| Library header | Rays from the title to the far edge |
| Detail or hero without a wide picture | Rays opening at the far right |
| Pages for no single kind (Settings, Request, Stats) | `spectrum`: a neutral sheet, then the mark's own five papers. Controls lie on a dark tray |

`PaperFan` stands in for missing artwork: rays across the whole cover in the kind's papers, behind a title sheet. The same title always gets the same fan.

## Surfaces

| Class or shadow | Use |
| --- | --- |
| `paper` | Adds the grain to any flat colour |
| `shadow-card` | A cover or a raised control |
| `shadow-panel` | A panel or row lifted off the room |
| `shadow-elevated` | Menus, dialogs, a card being picked up |
| `shadow-well` | A sunken field |
| `choice-well` with `glide-item` | A row of choices; the raised sheet slides to the chosen one |

Radii run 4, 6, 8, 10 and 12 px. Only play buttons and portraits are round. Separate things with shadow and space before reaching for a border.

A sheet and whatever lies exactly on it share one radius. Never leave a bright sheet hidden under a dark one at a rounded corner: each layer is softened separately there, so the bright one shows as a light rim.

## Type

| Face | Use |
| --- | --- |
| Geologica | Headings and titles |
| Hanken Grotesk | Everything else, with tabular figures for numbers |
| Literata | Reading books |
| System monospace | Real code, paths and identifiers |

Use sentence case, without letter-spaced capitals. Interface text is 12, 13, 14 or 16 px; headings step through 18, 20, 24, 28, 32, 40 and 48 px. Nothing is smaller than 12 px. Running text stops at about 68 characters a line. Labels name things; the interface has no taglines or explanatory copy that a clear label would make unnecessary.

## Controls

- One cream button per view, for the main action. Other buttons are raised neutral paper. Use ghost buttons in toolbars.
- Focus is a 2 px cream outline.
- Selected media gets a 3 px cream outline and a cream check.
- Progress bars use the kind's bright paper.

## Proportion and layout

- **Page edges:** `--spacing-gutter`, 16 px on a phone and 24 px from 640 px up. A sheet that bleeds takes the same amount back, so titles, toolbars and lists share one left edge.
- **Spacing:** space inside a group is smaller than space between groups.
- **Control heights:** `--spacing-control-xs`, `-sm`, `control` and `-lg` are 28, 32, 40 and 44 px. On touch screens they grow to 32, 40, 44 and 44 px, and small buttons reach past their edge. A pointer target is never under 24 px.
- **Contrast:** text keeps at least 4.5:1 against its paper, quiet labels included.
- **One sheet deep:** a list or grid is already a sheet. Do not put it inside another panel.
- **Headers:** a detail header leads with artwork, name and playing, then one row for rating, favourite and organized. Upkeep such as editing and identifying sits behind that row's menu.

## Motion

| Token | Time | Use |
| --- | --- | --- |
| `--duration-press` | 70 ms | A press |
| `--duration-fast` | 140 ms | Colour, hover, closing |
| `--duration-normal` | 180 ms | Lifting, menus opening, cards arriving |
| `--duration-moderate` | 260 ms | Tabs, folds |
| `--duration-slow` | 320 ms | Dialogs, artwork travelling to its page |

- **Pages:** a page is complete on its first frame. Headers, papers, titles and actions never fade, slide or fan in, and going back shows the page exactly as it was.
- **Review:** the activity review is the one place that performs. Each card's sheets sweep in from the left and its contents land after them; going back slides the top sheet away.
- **Deal:** new cards arrive together, 10 ms apart (`.deal` with `--deal`).
- **Lift:** a card rises 4 px and grows 3% under the pointer, and presses back down.
- **Wait:** a loading mark or placeholder appears only after 180 ms, so a quick load never flashes one.
- **Hold:** anything that arrives after the first frame has its space kept, so nothing on the page moves to make room.
- **Fold:** folds, tabs and ticks move only when someone works them, never because a page was drawn with them open.
- **Glide:** the raised sheet slides between choices.
- **Grow:** menus open from the control that opened them.
- **Stack:** the mark's slices stack while something loads. This is the only loop.

Use `ease-enter` for arriving, `ease-exit` for leaving and `ease-settle` for a small landing. Reduce Motion drops the travel and keeps every state change; `styles/motion.css` does this for the whole app.

## Charts

- A kind's data uses its bright paper.
- An amount uses one neutral ramp from charcoal to cream, with a key.
- Never encode a value in colour alone.
- Group data when bars would become too thin to read, and say so in the key.

## Where things live

| Part | Place |
| --- | --- |
| Tokens, paper, motion | `apps/web-svelte/src/styles` |
| Papers | `packages/ui-svelte/src/tokens/papers.ts` |
| Primitives, `PaperCut`, `PaperFan` | `packages/ui-svelte/src` |
| Covers | `apps/web-svelte/src/lib/components/thumbnails` |
| Library and detail headers | `PageHeader`, `ManagePageHeader`, `EntityDetail` |

Change the shared part before styling a route.
