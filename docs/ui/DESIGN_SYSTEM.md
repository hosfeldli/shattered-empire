# Shattered Empires interface: design system

- **Status:** authoritative for new UI work (2026-12-12). Art direction: [HANDOFF_UI.md](../HANDOFF_UI.md).
- **Where it lives:** tokens and shared components in `Runtime/Resources/UI/SE.uss` (`:root`) and `Runtime/UI/UiKit.cs`;
  icons in `Runtime/UI/Icons.cs`; each area's own sheet (`SE.Hud`, `SE.Command`, `SE.Minimap`, `SE.Menu`, `SE.Feedback`)
  only uses `var(--se-*)` tokens. Painter2D code reads the same colours with `UiKit.Token("accent")`.

## Principles

1. **The battlefield is the screen.** Panels are docked to the edges, compact, and appear only with their subject.
2. **One accent.** Warm brass (`--se-accent`) marks focus, hover, selection and primary actions. Team colours mean
   ownership only. No saturated blues (they fight the sky rim on units).
3. **Nothing jumps.** Changing text sits in fixed-width slots; values update in place; panels resize smoothly.
4. **Every control explains itself.** A tooltip or side card names it, gives its key, and says why it is unavailable.
5. **Cheap.** No per-frame allocation or layout; rebuild on a signature change; pool rows; Painter2D for glyphs.

## Colour tokens

| Token | Use |
|---|---|
| `--se-surface-0/1/2`, `--se-surface-hover` | glass panels (0 lightest backing, 1 panels, 2 controls), hover fill |
| `--se-line` | 1 px borders and dividers |
| `--se-accent`, `--se-accent-dim` | brass: focus, selection, primary, section labels; dim for panel top edges |
| `--se-text`, `--se-text-dim` | body text; secondary text |
| `--se-good`, `--se-warn`, `--se-bad` | state: healthy / done, warning / unaffordable soon, danger / refused |
| `--se-friendly`, `--se-ally`, `--se-neutral` | relation colours (you, allies, neutral); rivals use their player colour (`UiKit.RelationColor`), and the colourblind setting swaps the palette |
| `--se-focus` | keyboard focus ring |

Rules: text on glass is `--se-text` (never pure white on bright ground); red is for danger and refusals only; a state is
never shown by colour alone (add a glyph, an edge or words: lock, check, pill text).

## Type scale

Barlow Semi Condensed for everything functional; Cormorant only for display and titles.

| Class | Size | Use |
|---|---|---|
| `.se-t-display` | 46 | result banners (Victory) |
| `.se-t-title` / `.title` | 26 | page and panel titles |
| `.se-t-heading` / `.heading` | 16 semibold | card names, section heads |
| `.se-t-label` | 11 semibold, tracked, brass | small caps labels ("EVENT LOG", "TIP", "MINIMAP") |
| `.se-t-body` | 14 | descriptions |
| `.se-t-caption` / `.muted` | 12–13 dim | help lines, meta |
| `.se-t-numeric` | 14 semibold, right | numbers in tables and bars |
| keycaps (`.se-sel-keycap`, `.se-radial-keycap`) | 9 semibold on dark | bound keys on buttons and wedges |

## Spacing, size and shape

- 4 px grid: `--se-space-1` 4, `-2` 8, `-3` 12, `-4` 16, `-6` 24. Screen gutter 16.
- Control heights: 28 (small icon buttons), 36 (standard buttons, order buttons), 44 (tiles), 48 (headers, portraits).
- Radius: `--se-radius` 6 (panels), `--se-radius-small` 4 (controls); round buttons on the minimap are 30 with radius 15.
- Panels: `.glass` (surface-1, 1 px line, brass top edge). Corner panels always have their own backing (the vignette
  darkens corners).

## Components (UiKit)

`UiKit.El / Text / Button / IconButton / Segmented / Switch / SliderRow / SettingRow / BoundedScroll`,
`UiKit.Fx / Show / Hide / HideAndRemove / EnterChildren` (motion), `UiKit.RelationColor`, `UiKit.Token`,
`UiKit.SmoothResize`, `UiKit.PageStack` (Escape-able pages). Hud helpers: `OrderButton` (icon + keycap + reason,
Hud.Selection.cs), `CardBar`, `Hint`, `LogEvent`.

Patterns:
- **Disabled with a reason:** dim to .45 but keep hoverable; the tooltip ends "Unavailable: …"; a click says the reason.
- **Wheel wedge looks:** ready; locked (dim + lock); unaffordable (warm tint, red keycap, no lock); done (soft + green
  check). The side card beside the ring carries the full text.
- **State pill:** a rounded 24 px label tinted good / warn / bad (selection panel).
- **Keycaps:** always from `InputFacade.KeyLabel` / `KeyFor`, never hard-coded.

## Motion

- Panels and cards fade with a short slide or scale: about 180 ms ease-out in, 140 ms ease-in out (`UiKit.Fx` variants
  `--up`, `--down`, `--left`, `--cdown`, `--cup`, `--fade`). Transitions run in real time (also while paused).
- Hover: 120 ms colour and a 1.03–1.05 scale on tiles and chips; press 0.95–0.97.
- "Reduce UI motion" (`.se-calm`) makes every transition instant; new animated classes add a `.se-calm` override.

## Sound

Cues in `AudioDirector.Ui`: `click` (button press), `hover` (quiet, new enabled button), `confirm` (an order or a
success, .5), `denied` (a refusal, .6), `notify` (alerts, pings). Alerts and pings follow Settings › Alert sounds; order
confirm and denied follow Settings › Order sounds. The director drops cues closer than 35 ms; throttle repeated cues
(pings: 1 s).

## Icons

Code-drawn vectors in `Icons.cs` (`IconElement(kind)`), one per unit type id, building, resource, order and ability;
console glyphs in `Hud.Console.cs` (`Glyph`). Rules: a 1:1 grid, a distinct silhouette readable at 16–20 px, one stroke
weight per size, tinted by state (never coloured by team except ownership marks). Sizes: 16 (small buttons), 20 (buttons),
24–30 (tiles, wedges), 36 (portrait).
