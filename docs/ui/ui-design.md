# Galaxy Navigator: uGUI build spec

This spec describes the in-game UI for KSP-ProceduralGalaxies. It is built in uGUI with TextMeshPro on our own ScreenSpaceOverlay canvas. It does not use IMGUI or the stock PopupDialog skin. It copies the visual language and the construction patterns of the owner's Boundless Missions (BM) sidebar, so the two mods read as one product.

- Interactive mockup: [`galaxy-ui-mockup.html`](galaxy-ui-mockup.html). Open it in a browser. Every colour in it is a CSS custom property taken from BM's `Theme.cs`.
- BM paths below are relative to `boundlessmissions-modside/GeneKerman/UI/Gui/` unless a full path is given. Line numbers were read from the clone this spec was written against.
- Constraints come from `docs/research/07-mapview-ui.md` (own galaxy camera, virtualized ScrollRect, 4–10 Hz change-only updates, TMP, renames are display-only) and `00-SUMMARY.md` §3, §4 and §8.

---

## 1. The visual language in one paragraph

The ground is a near-black wash (`#0a0a0a` at 94 % alpha) with a 1 px `#262626` outline and 11 px corners, floating over the live scene. All neutrals are pure greys (4 / 6 / 11 / 12 / 15 / 16 / 20 / 30 / 60 / 96 % lightness). The only hue is one green (`#6ad26a`), used for the active tab, primary buttons, focus outlines, selected-row outlines, the "on" switch and toast titles. Text is Noto Sans (KSP's own SDF font) at five sizes: 11, 13, 15, 17 and 20 px. Body text is 13 px. Muted 11 px text carries labels, hints and secondary lines. Section labels are 11 px, upper case and muted. Spacing uses 4, 8, 12, 16 and 24 px. Controls have 6 px corners. Cards, panels and windows have 11 px corners. Rows have no fill at rest. Hover is a faint grey wash. Selection is a 2 px green outline, never a fill. Segmented chips show the chosen one with a lighter grey ground (`#333` with a `#4d4d4d` edge) and leave the others transparent with muted captions. There are no shadows, gradients, blur or animation, apart from the 0.25 s panel expand and the 0.5 s toast fades. Captions are plain text: `X` closes, `< Back` goes back, `Refresh`, `Copy` and `Clear` do what they say. Icons are rare and procedural.

---

## 2. Theme tokens

Reuse `Theme.cs` as is. Copy it into our assembly as `ProceduralGalaxies.UI.Theme` and keep the field names, so a later shared package is a rename. KSP renders in gamma space, so a `Color` component is the sRGB value directly (`Theme.cs:13-15`). Do not linearize.

### 2.1 Colour

| Token (CSS / C#) | Value | sRGB | BM source | Used for |
|---|---|---|---|---|
| `--background` / `Background` | `Gray(0.04f)` | `#0a0a0a` | `Theme.cs:32` | base of the panel wash |
| `--foreground` / `Foreground` | `Gray(0.96f)` | `#f5f5f5` | `Theme.cs:34` | all primary text |
| `--card` / `Card` | `Gray(0.06f)` | `#0f0f0f` | `Theme.cs:36` | cards, toasts, notices |
| `--secondary` / `Secondary` | `Gray(0.12f)` | `#1f1f1f` | `Theme.cs:38` | Secondary button, window header bar, Ghost hover |
| `--muted` / `Muted` | `Gray(0.11f)` | `#1c1c1c` | `Theme.cs:40` | row hover and pressed (at alpha), switch track off |
| `--muted-foreground` / `MutedForeground` | `Gray(0.60f)` | `#999999` | `Theme.cs:42` | labels, hints, secondary lines, unchosen chip captions |
| `--border` / `Border` | `Gray(0.15f)` | `#262626` | `Theme.cs:44` | every 1 px outline, dividers |
| `--input` / `Input` | `Gray(0.16f)` | `#292929` | `Theme.cs:46` | text field fill |
| `--selected` / `Selected` | `Gray(0.20f)` | `#333333` | `Theme.cs:54` | chosen segmented chip |
| `--selected-border` / `SelectedBorder` | `Gray(0.30f)` | `#4d4d4d` | `Theme.cs:60` | outline of the chosen chip |
| `--primary` / `Primary` | `(0.4157, 0.8235, 0.4157)` | `#6ad26a` | `Theme.cs:63` | the one accent |
| `--primary-foreground` / `PrimaryForeground` | `(0.048, 0.112, 0.048)` | `#0c1d0c` | `Theme.cs:65` | text and icons on green |
| `--accent` / `Accent` | `(0.096, 0.144, 0.096)` | `#182518` | `Theme.cs:67` | Selection strip and chosen Choice card ground |
| `--accent-foreground` / `AccentForeground` | `(0.538, 0.862, 0.538)` | `#89dc89` | `Theme.cs:69` | text on the accent ground, selected row name |
| `--destructive` / `Destructive` | `(0.81, 0.19, 0.19)` | `#cf3030` | `Theme.cs:71` | destructive buttons, failed checks |
| `--destructive-foreground` | `Gray(0.98f)` | `#fafafa` | `Theme.cs:73` | text on red |
| `--panel-background` / `PanelBackground` | `(0.04, 0.04, 0.04, 0.94)` | `rgba(10,10,10,.94)` | `Theme.cs:82` | panel and FloatWindow ground |
| `--status-warning` / `Status("warning")` | `(0.90, 0.70, 0.25)` | `#e6b340` | `Theme.cs:344` | "Locked" badge |
| `--status-info` / `Status("info")` | `(0.38, 0.63, 0.92)` | `#61a1eb` | `Theme.cs:346` | destination marker, "Preview" badge |
| (success, danger) | same as Primary, Destructive | | `Theme.cs:343,345` | check pips |

Derived state colours. BM bakes these into sprites (`UIF.Button`, `UIF.cs:704-783`) rather than tinting, because `CanvasRenderer` clamps tint colours above 1 (`UIF.cs` comment above `Sprites.BindStates`):

| State | Rule | Value | Source |
|---|---|---|---|
| Primary hover / pressed | `Lighten(fill, .12)` / `Darken(fill, .12)` | `#7cd77c` / `#5db95d` | `UIF.cs:716-719` |
| Destructive hover / pressed | same rule | `#d54949` / `#b62a2a` | `UIF.cs:720-723` |
| Ghost rest / hover / pressed | transparent / Secondary / Muted, Border outline | | `UIF.cs:724-727` |
| Selected hover / pressed | `Lighten(.10)` / `Darken(.10)` | `#474747` / `#2e2e2e` | `UIF.cs:728-741` |
| Secondary hover / pressed | `Lighten(.14)` / `Darken(.10)` | `#3e3e3e` / `#1c1c1c` | `UIF.cs:742-745` |
| Disabled (any button) | fill alpha × 0.4, stroke alpha 0.4, caption unchanged | | `UIF.cs` BindStates call in `Button` |
| Row hover / pressed | Muted @ 0.4 / @ 0.8 | | `UIF.cs:864-875` |
| Row selected | Primary @ 0.85 outline, `BorderWidthSelected` = 2 | | `UIF.cs:864-867`, `Theme.cs:115` |
| Choice hover (chosen) | `Lighten(Accent, .10)` | `#2f3b2f` | `UIF.Choice`, `UIF.cs:1082` |
| Text field focus / hover | outline turns Primary | | `UIF.TextField`, `UIF.cs:888` |
| Text selection | Primary @ 0.35 | | `UIF.TextField` |
| Placeholder | MutedForeground @ 0.7 | | `UIF.TextField` |
| List host ground | Muted @ 0.35 + Border, RadiusSm | | `BodyPicker.cs` `Build` |
| Info strip | Muted @ 0.5 + Border, RadiusSm, pad 8 | | `SettingsPanel.cs` `BuildServerCard` |

New tokens this mod adds. They are data colours, not theme colours. Keep them in a separate `GalaxyPalette` class so `Theme` stays a copy of BM's:

| Token | Value | Meaning |
|---|---|---|
| `--sc-bd` … `--sc-o` | `#c2643c #ffb56c #ffd2a1 #fff4ea #f8f7ff #cad7ff #aabfff #9bb0ff` | star colour per `SpectralClass` (blackbody approximations) |
| `--body-rocky / gas / ice / moon` | `#b8997a #d9b77e #9cc7d9 #8f8f8f` | body-type pip |
| `--nebula-*`, `--dust` | see mockup | galaxy-camera impostors (shader inputs, not uGUI) |

BM's IMGUI palette (`GeneKerman/UI/GKSkin.cs:49-68`, blue-greys such as `(0.08, 0.08, 0.1)`) is the old look. Do not use it.

### 2.2 Geometry and type

| Token | Value | Source |
|---|---|---|
| `Radius` | 11 (cards, panel, windows, toasts) | `Theme.cs:96` |
| `RadiusSm` | 6 (buttons, chips, badges, fields, rows, list hosts) | `Theme.cs:98` |
| `RadiusPill` | 14 (unused here) | `Theme.cs:100` |
| `Space1..Space6` | 4, 8, 12, 16, 24 | `Theme.cs:102-106` |
| `BorderWidth` / `BorderWidthSelected` | 1 / 2 | `Theme.cs:109,115` |
| `FontXs / Sm / Base / Lg / Xl` | 11 / 13 / 15 / 17 / 20 | `Theme.cs:120-124` |
| Font | first match of `NotoSans-Regular SDF`, `NotoSans`, `Calibri SDF`, `LiberationSans SDF` | `Theme.cs:165-171` |
| Reference resolution | 1920×1080, `MatchWidthOrHeight` = 1 (height) | `SidebarController.cs:251` area |
| Canvas `sortingOrder` | 100 | `SidebarController.cs:237` |

Type roles. All roles are BM's, and none are invented:

| Role | Size | Weight | Colour | BM example |
|---|---|---|---|---|
| Window title | 17 | bold | Foreground | header "Boundless Missions" (`SidebarController.cs:345`) |
| Panel heading | 15 | bold | Foreground | `UIF.PanelHeader` |
| Detail title (object name) | 20 | bold | Foreground | new use of `FontXl` |
| Card heading | 13 | bold | Foreground | Settings cards ("Server", "Privacy") |
| Body / row name / button | 13 | regular | Foreground | `UIF.Label` default |
| Label / hint / secondary line | 11 | regular | MutedForeground | `UIF.Muted` |
| Field label | 11, upper case | regular | MutedForeground | `ContractsPanel` `Field()` |
| Group header row | 11 | bold | MutedForeground | contract week header |
| Toast title | 13 | bold | Primary | `ToastHost.Show` |

Digits: KSP's Noto Sans SDF draws figures at equal advance, which is what live columns need. Right-align every live number. TMP has no `font-variant-numeric`. If a fallback font turns out proportional, set `TMP_Text.monospace` for the numeric label only (UNVERIFIED on KSP's TMP build).

---

## 3. Window architecture

One controller owns one canvas, as in BM. Everything below lives on it and inherits the render gate, input lock, font recovery and sprite refresh.

```
PG_Navigator (DontDestroyOnLoad, Canvas: ScreenSpaceOverlay, sortingOrder 100,
              CanvasScaler 1920x1080 match height, GraphicRaycaster,
              additionalShaderChannels = TexCoord1|Normal|Tangent)
 ├─ MapHud            breadcrumb, zoom, layer, legend (only while the galaxy map is active)
 ├─ Panel             the "sidebar": 400 px, widens to 880 px for master-detail
 │   ├─ Header (28)   title, recentre arrow, X; drag handle (WindowDrag)
 │   ├─ Divider
 │   ├─ Tabs          Galaxy, System, Favorites / Travel, Settings (2 rows, see below)
 │   └─ Content       one SidebarPanel host per tab
 ├─ Windows           FloatWindow layer: "Confirm travel"
 └─ Toasts            ToastHost, last child (paints over everything)
```

**Adapt `SidebarController` into `NavigatorController`.** It is the owner's code, so copy and trim:

- Keep: `Build` / `BuildHierarchy` / `BuildPanel` (`SidebarController.cs`, panel `Bg(PanelBackground, Radius, Border).Column(Space3).Pad(Space4)` at line 324), `RebuildTabStrip` (line 434, including the 1/2/3-row rule at line 451: 5 tabs give rows of 3 + 2, each an equal share of the row, Primary for the active tab and Ghost for the rest, FontXs, 24 px), `AnimateExpand`/`EaseOutExpo`/`ApplyExpand` (lines 832-877: X-scale open in 0.25 s, linear width change 400 → 880 when `WantsWide`), the drag offset, the `Recenter` arrow, `UpdateInputLock`/`UpdateTextLock`/`UpdateEscape` (lines 717, 1027, 1064), `PointerOverSidebar` (line 1092), `UpdateAssets` and `RefreshTextAfterSceneChange`, `OnSceneChange`, and `Destroy`.
- Drop: the consent, update and suspension gates in `ShouldRender`. Keep only `hiddenByGame` (F2 / `GameEvents.onHideUI`) and "a scene where the navigator exists" (section 7). Drop `ImageViewer` and `Limited`.
- Change: the panel's resting place. BM centres the panel. Over the galaxy map the centre is the thing being looked at, so the navigator's home is anchored left (`anchorMin/Max = (0,0)/(0,1)`, pivot `(0, 0.5)`, 24 px margin, vertical margin 24 instead of BM's 48). The X-scale expand then grows out of the left edge, and the recentre button returns the panel to that home. The map camera centres its focus point in the area right of the panel, as the mockup does (`screenCenter()`).
- Keep `SidebarPanel` (dirty-flag `Rebuild` plus per-tick `Poll`, `WantsWide`, `BeginAction`/`DrawStatus`) exactly. Panels: `GalaxyPanel`, `SystemPanel`, `FavoritesPanel`, `TravelPanel`, `SettingsPanel`.
- Keep `FloatWindow` + `WindowDrag` (`FloatWindow.cs`). Use it for the travel confirmation, because that flow is read against the scene. Header: Secondary bar, 28 px, RadiusSm, title FontSm bold, Ghost `X` 22×26. Ground: PanelBackground. Padding 12, spacing 8. Positions are remembered per title and clamped with a 12 px edge margin.
- Keep `ToastHost` (`ToastHost.cs:44-51`): 340 px wide, 50 px from the top, 20 px from the right, 8 px apart, 8 s, 0.5 s fades, at most 5, newest on top, click to dismiss. Click-through action: open the relevant tab (arrival opens System; destination set opens Travel).
- Copy `ScrollMemory`, `ScrollForwarder`/`ScrollRelay` and `FieldCullGuard` unchanged. Section 5 notes one caveat about `ScrollForwarder` and the virtual list.
- Copy `Sprites` (SDF 9-slice factory, `HideAndDontSave`, re-bind after scene loads, super-sampling via `SetPixelDensity`) and the label tracking plus the font-material clone in `UIF`/`Theme` (`Theme.FontMaterial`). These fix real KSP bugs: text vanishing in flight, and textures dying on scene change.

---

## 4. Component inventory

Every mockup element maps to a BM builder. "New" means we add it, built only from BM primitives and tokens.

| Mockup element | uGUI construction | BM source | Notes |
|---|---|---|---|
| Panel chrome | `UIF.Root` + `Bg(PanelBackground, Radius, Border)`, `Column(Space3).Pad(Space4)`, `ScrollForwarder` | `SidebarController.BuildPanel` | home anchored left (see above) |
| Header | `Box.Row(Space2).H(28).Fill(alpha 0)` + `Label(FontLg).Bold()` + `Grow` + recentre `IconButton(Arrow,24,13)` + `Button("X", Ghost, 24).W(30)` | `SidebarController.cs:342-` | `WindowDrag` on the header |
| Tab strip | `RebuildTabStrip` | `SidebarController.cs:434-470` | unchanged |
| Panel heading row | `UIF.PanelHeader` (26 px, FontBase bold, optional Ghost button 24 px) | `UIF.cs:1118` | "Current system", "Star details" go where BM puts "Refresh" |
| Card | `UIF.Card(...).Column(Space2).Pad(Space3)` | `UIF.cs:620` | detail card uses `Pad(Space4).Column(Space3)` like the contract detail |
| Button (5 styles) | `UIF.Button(parent, text, onClick, style, height)` | `UIF.cs:704` | heights used: 22, 24, 28, 30 |
| Icon button | `UIF.IconButton(parent, SpriteKey, ..., Ghost, 24, 14)` | `UIF.cs:785` | favourite star, recentre arrow |
| Favourite star (row) | `IconButton(StarIcon(fav,14))`, Ghost in both states | `PlayerPicker.cs:439-456` | filled Primary when on, hollow MutedForeground 2 px stroke when off |
| Favourites-only filter | `IconButton`, Primary when on with a PrimaryForeground star | `PlayerPicker.cs:227-235` | beside the search field |
| Segmented chips (class filter, sort, density, Hz) | `Button(..., active ? Selected : Ghost, 24)`, `Label.Size(FontXs)`, inactive caption MutedForeground | `ContractsPanel.FilterButton`, `ContractsPanel.cs:769` | class chips: `PrefW(0).Flex(1)` so nine fit 368 px |
| Text field | `UIF.TextField(parent, value, placeholder, 28/30)` | `UIF.cs:888` | search, rename, read-only seed (`Interactable(false)`) |
| Badge | `UIF.Badge(parent, text, accent)`; neutral variant `Badge(text, MutedForeground, Secondary)` | `UIF.cs:815` | class badge in star colour; "Current system" Primary; "Locked" warning |
| Pip | `Box.Dot(color, 8)` | `UIF.cs` `El.Dot`; `ContractsPanel.cs` row pip | star colour, body type, check state |
| Switch | `UIF.Switch(parent, label, hint, on, onChange)` | `UIF.cs:999` | Favorite, Favorites first, Open map with window |
| Choice cards | `UIF.Choice(parent, title, subtitle, selected, onClick)` ×2 in a `Row(Space2)`, each `PrefW(0).Flex(1)` | `UIF.cs:1082`, `SettingsPanel.BuildServerCard` | Cruise / Jump |
| Selection strip | `UIF.Selection(parent, label, value, onClear)` | `UIF.cs:1139` | Destination, "Viewing <star>", window "To" line |
| Notice | `UIF.Notice(parent, title, body)` | `UIF.cs:1168` | empty states, "between systems" |
| Field grid | rows of two `Field(label, value)` cells, `Row(Space4)`, label FontXs upper muted over value FontSm | `ContractsPanel.BuildFieldGrid`/`Field` (around line 1476) | live cells keep a `Lbl` reference for `Poll` |
| Info strip (VBID) | `Box.Column(1).Pad(Space2).Bg(Alpha(Muted,.5), RadiusSm, Border)` | `SettingsPanel` "Connected" strip | VBID text: read-only `TMP_InputField` so it can be selected; `Copy` writes `GUIUtility.systemCopyBuffer` |
| Inline confirm | Destructive + Ghost buttons in a 28 px row, each `Flex(1)` | `SettingsPanel.cs:295` (data-sharing off) | density change |
| List host | `Box.Column(1).Pad(Space1).Bg(Alpha(Muted,.35), RadiusSm, Border)` | `BodyPicker.Build` | wraps both virtual lists and the destination picker |
| Clickable row | `UIF.ClickableRow(parent, onClick, selected, RadiusSm)` sprite states | `UIF.cs:841` | virtual rows reuse the same sprite keys (section 5) |
| Group header row | ClickableRow 24 px, FontXs bold muted + count | `ContractsPanel` week header | Favorites grouped by sector |
| Divider | `UIF.Divider` | `UIF.cs:1236` | |
| Scroll view | `UIF.ScrollView(parent, out content, key)` | `UIF.cs:1261` | detail, settings, favourites |
| FloatWindow | `NavigatorController.AddWindow(new TravelConfirmWindow(), 380, h, offset)` | `FloatWindow.cs` | |
| Toast | `NavigatorController.Toast(title, message)` | `ToastHost.cs` | |
| **New:** stepper | `Ghost IconButton "-"` + value Label `W(72).Align(Right)` + `Ghost "+"`, 24 px | built from `UIF.Button` | BM has no slider; three discrete steps read better than a drag |
| **New:** progress bar | track `Bg(Muted, RadiusSm, Border).H(8)`, fill child `Fill(Primary)` with `anchorMax.x = f` | primitives | cruise progress |
| **New:** column header | Row, FontXs upper muted, bottom `Divider` | primitives | above both virtual lists |
| **New:** virtual list | `VirtualList` (section 5) | replaces `ScrollView` content for big lists | |
| **New:** thin scrollbar | `Scrollbar` on the virtual list, handle `Bg(Selected, RadiusSm)`, 6 px, no track | primitives | BM's ScrollView has no scrollbar; a 20 000-row list needs one to jump |
| **New:** map HUD | small panel `Bg(PanelBackground, Radius, Border).Pad(Space2)` with Ghost buttons | primitives | only drawn while the galaxy map is active |

Do not add hover tooltips, animations or icon fonts. BM has none.

---

## 5. Virtualized list

Used by the Galaxy star list (one sector holds about 1 000 stars in the outer disc and about 20 000 near the core at default density) and by the System body list (up to about 45 bodies, kept on the same code path). This is a clean-room design after the pattern in 07 §4. MechJeb's `VirtualList` is GPL-3: read it, do not copy it.

### 5.1 Structure

```
ListHost  (BodyPicker-style ground, Column, Flex 1)
 ├─ ColumnHeader (Row, 18 px)
 └─ Viewport (ScrollRect: vertical, Clamped, inertia off, scrollSensitivity 24 to match UIF.ScrollView;
     │        RectMask2D; transparent raycast catcher Image, as in UIF.ScrollView)
     ├─ Content (anchored top, NO LayoutGroup, NO ContentSizeFitter; sizeDelta.y = count * RowHeight)
     │   └─ Row[0..P-1]  pooled, anchored top-stretch, anchoredPosition.y = -i * RowHeight
     └─ Scrollbar (new, see section 4)
```

- **Fixed row height.** Galaxy rows are 40 px. System rows are 44 px. A row's own children are anchor-placed, not laid out by a LayoutGroup, so a text change never triggers `LayoutRebuilder`. A row is: pip (8) · name over sub-line (flex) · number over sub-number (right-aligned, fixed 110 px) · star IconButton (24).
- **Pool size** `P = ceil(viewportHeight / RowHeight) + 4` (2 rows of overscan each side). Recompute on viewport resize (canvas scale change, panel widen).
- **Slot mapping** `slot = i % P`. On `ScrollRect.onValueChanged`, walk `first .. first+P-1`. Bind only the slots whose `boundIndex != i`, set their `anchoredPosition`, and `SetActive(false)` slots past `count`. Write a RectTransform only when its value changed.
- **Sprites.** Each row is a `Button` plus `Image` with `Sprites.BindStates(rest, hover, pressed, rest)` exactly as `UIF.ClickableRow` makes them. Two key sets (selected, not selected) are shared by every row, so a selection change is one `spriteState` swap on two slots, not a rebuild. Build pool rows once with `UIF`, so they enter `Sprites.bindings` and the label registry and survive scene loads.
- **The list rebuilds itself, not the panel.** Same rule as `BodyPicker.RefreshList` / `PlayerPicker`: typing in search, toggling a class chip or re-sorting swaps the index array and rebinds visible rows. Only a change of sector or tab marks the panel dirty. `SidebarPanel.Tick` already defers a rebuild while a text field is focused (`SidebarPanel.cs:172`). Keep that.

### 5.2 Data flow

```
worker thread                                main thread (Poll, gated to the chosen Hz)
-------------                                ------------------------------------------
SectorGenerator.Generate(sector)  ─┐
filter (class set, favourites,     │  int[] view + double[] distance
 query) + sort key  ───────────────┴────────▶ swap in; count = view.Length; rebind visible rows
Kepler propagator for non-materialized       for each visible row: compute strings, write only on change
 bodies (double structs, no Unity)
```

- **Index array, not objects.** The view is an `int[]` of star indices into the sector's struct-of-arrays (positions, mass, class, velocity: `StarRecord` values unpacked once). Never allocate a row model per star.
- **Filtering and sorting run off-thread** and carry a `generation` token. A stale result (sector changed, filter changed) is dropped on arrival. Name search matches the catalogue string, the delta-layer custom name, or an exact index. A pasted VBID (`Vbid.TryParse`) or `x.y.z` navigates instead of filtering.
- **Selection is by VBID**, never by row index, so re-sorting while moving (cruise) keeps the selected star highlighted wherever it lands.
- **Stable scroll.** When the array is swapped, keep the first visible row's VBID at the same pixel offset if it is still present; otherwise clamp. `ScrollMemory` keys by list identity (`"galaxy:" + sector`, `"system:" + starVbid`), in pixels, as BM does.

### 5.3 Live values

- **Cadence.** One unscaled timer per panel, rate from Settings (4, 5, 8 or 10 Hz; default 5). Updates run only for the visible tab and only for visible rows. Off-screen rows cost nothing.
- **Change-only writes.** Each slot caches the last string, or better the last quantised value (for example distance in thousandths of a light-year as a `long`), per live cell. Format and assign `TMP_Text` only when the quantised value changed. Use `TMP_Text.SetText(string format, float)` or a reused `char[]` with `SetCharArray` to avoid per-tick garbage. The mockup's footer shows "N of M visible values rewritten last tick" to make this visible. Keep that counter as a debug overlay.
- **What is live.**
  - Galaxy rows: distance from the active vessel (ly) and relative speed (km/s).
  - Star detail: distance, relative velocity, range rate (signed, "closing" / "receding"), and galactic longitude.
  - System rows: altitude and true anomaly.
  - Body detail: altitude, orbital speed, true anomaly and mean anomaly.
  - Stars move with proper motion over UT, so their distances only visibly change during a cruise, when the vessel moves at 0.15 c and UT is skipped. This is correct, and the change-only writes make the quiet case free.
- **Sources.** Materialized bodies use stock `Orbit` getters on the main thread. Everything else uses our double Kepler propagator (worker) or the closed form inline for the visible handful. Never call `Localizer` or Unity APIs off the main thread (07 §3).
- **Re-sort while moving.** During a cruise, a distance-sorted list re-sorts at most once a second, off-thread, with the stable-scroll rule above.

### 5.4 Caveats with BM helpers

- `ScrollForwarder` resolves `GetComponentInChildren<ScrollRect>()`. With master-detail open that is whichever comes first in the hierarchy (list or detail). Give the forwarder an explicit target: the list when the pointer is left of the split, otherwise the detail.
- `UIF.ScrollView` sets `Fit` on its content. The virtual list must not, because it sets `sizeDelta` itself.

---

## 6. Screens

Layouts in BM builder terms. Widths assume the 368 px inner column (400 − 2×16). Wide mode: list column `PrefW(380).Flex(0,1)` and detail `Flex(1,1)` in a `Row(Space3)`, exactly as `ContractsPanel` does with `ListWidth = 380` (`ContractsPanel.cs:56, 203-206`).

### 6.1 Galaxy (`GalaxyPanel`, `WantsWide` when a star is selected)

```
PanelHeader "Sector 12.-3.0"                         [Current system] Ghost 24
Row 22: Ghost-dim xs crumbs  Galaxy / Core / Sector 12.-3.0         muted "stars resolved"
Row 28: TextField "Search name or number, or paste a VBID" (Flex) + star IconButton 28
Row 24: chips All BD M K G F A B O  (Selected / Ghost-dim, equal flex)
Row 24: "Sort" muted + chips Distance Mass Name                      muted "19,017 stars"
ListHost: header STAR | DISTANCE / V REL ; VirtualList 40 px rows
Row 18: muted footer "Live 5 Hz · 3 of 32 visible values rewritten last tick"
```

Row: pip in star colour · name (FontSm, Ellipsis; AccentForeground bold when selected) over `K · 0.71 Msun · #17` (muted xs; "Current system" in AccentForeground when it is) · `3.754 ly` over `53.7 km/s` · star button. The sort puts favourites first when that setting is on.

Navigation: the map is the primary way to move between sectors and regions. The crumbs zoom the map to that level. "Current system" re-centres. Pasting `12.-3.0` or a VBID jumps. Selecting a star in the list pans the map to it. Clicking a star on the map selects it and opens this tab.

### 6.2 Star detail (right pane, or full pane under 760 px)

```
Row 26: [< Back] Ghost 24                                   [Show on map] Ghost 24
ScrollView (key "detail:<vbid>") > Card Pad16 Column12:
  Badges: "K class" (star colour) · "Current system" / "Destination" · "Favorite" (neutral)
  Label FontXl bold: display name ;  muted xs "Catalogue name PG 12.-3.0-17"
  DISPLAY NAME  TextField(placeholder = catalogue name) + [Rename] Primary W76
                muted "Changes only the name you see. Saves, science and other mods keep using PG 12.-3.0-17."
                [Use catalogue name] Ghost 24 (only when renamed)
  Switch "Favorite" / "Listed under Favorites and labelled on the map."
  Divider
  Field grid: Distance* · Relative velocity* · Range rate* · Mass · Luminosity · Surface temperature ·
              System (6 planets, 9 moons) · Position in sector
  Divider ; GALACTIC ORBIT
  Field grid: Distance from core · Height above plane · Orbital speed · Galactic year (Myr) ·
              Galactic longitude* · Sector
  Info strip: VBID (xs, selectable) + [Copy] Ghost 22
  [Set as travel destination] Primary 28 ; [View system] Secondary 28
(* = live)
```

Rename goes through `DeltaLayer.Rename` (which applies `NameSanitizer`: 64 chars, no braces, no control characters, `//` collapsed). An empty field restores the catalogue name. The result toast says "Renamed: PG 12.-3.0-42 is now Hjalmar's Star." If the star is materialized, also push the name to `bodyDisplayName` and refresh our own map captions (07 §5, §7.1). Never touch `name` or `bodyName`.

### 6.3 System (`SystemPanel`)

```
PanelHeader "<star display name>"                    [Star details] Ghost 24
Row 22: Badge "Current system" (or "Preview", info) · class badge · muted "PG 12.-3.0-17 · 0.71 Msun"
(preview only) Selection "Viewing <name> [Clear]" + muted "Generated from the seed for browsing. Nothing is loaded into the game until you travel there."
Row 22: muted "6 planets, 9 moons"                    muted UT "Y14, D203, 3:50:35"
ListHost: header BODY | ALTITUDE / TRUE ANOMALY ; VirtualList 44 px rows (moons indented 18 px)
footer
```

Row: indent · pip (body type) · name over `Rocky · 0.76 atm · 11.72 m/s² · e 0.126` · `3.3334 Gm` over `ν 12.2016°` · star.

Body detail: same chrome as the star detail. Badges: type and "Atmosphere" / "No atmosphere". ORBIT (LIVE): Altitude*, Orbital speed*, True anomaly*, Mean anomaly*, Period (KSP time), Eccentricity, Semi-major axis, Inclination, Apoapsis, Periapsis. PHYSICAL: Radius, Surface gravity (m/s² and g), Atmosphere (atm at datum, height km), Sphere of influence, Rotation period, Gravitational parameter. VBID strip.

Between systems (data-only traveller), the tab shows a Notice: "You are between systems. Cruising to <name>. Bodies appear when you arrive."

### 6.4 Favorites (`FavoritesPanel`)

PanelHeader "Favorites" + muted "N saved". Chips All / Stars / Bodies on the left and Distance / Name on the right. A ScrollView of sector groups: a group header row (`SECTOR 12.-3.0`, count) over a Card holding rows separated by `Divider`, as the contract inbox does. Each row: pip · name over `Star · G · 1.02 Msun` or `Gas giant · Lantern` · live distance over sector · filled star (click to remove). Not virtualized: the delta layer is small. Favourites whose star no longer exists at the current density stay in the save. They are counted in a muted line, not shown.

### 6.5 Travel (`TravelPanel`, narrow)

```
PanelHeader "Travel"
Selection "Destination  Hjalmar's Star  [Clear]"
   or Notice "No destination yet." + list host (150-180 px) of favourites and the 12 nearest stars
MODE: Choice "Cruise / Exit radius, then skip time" | Choice "Jump / Arrive after about one day"
Card "Estimate": Distance* · Cruise speed (0.15 c) or Time skipped · Travel time* · Arrival date* ·
                 Departure ΔV · Arrival ΔV ;  muted note about R_entry and the 1e12 s UT limit
BEFORE YOU GO: Card of check rows (Dot 8 + label + optional Ghost fix button 22 + Badge OK/Blocked)
               muted detail line under each
[Review trip] Primary 28 — disabled with the reason as its caption ("Choose a destination first",
                           "Resolve the checks above")
```

Checks are re-evaluated every tick. The section re-renders only when the pass/fail signature changes:

| Check | Source | Fix button |
|---|---|---|
| Not landed or splashed down | `vessel.situation` | none |
| Not in an atmosphere | `vessel.altitude < mainBody.atmosphereDepth` | none |
| Time warp at 1× | `TimeWarp.CurrentRateIndex == 0` | "Set 1×" → `TimeWarp.SetRate(0, true)` |
| No maneuver nodes | `vessel.patchedConicSolver.maneuverNodes.Count == 0` | "Delete nodes" (removes them; the toast says how many) |
| No other loaded vessels within 2.5 km | `FlightGlobals.VesselsLoaded` | none |
| Beyond the exit radius (cruise only) | distance from the ProxyStar ≥ R_exit | none |

"Review trip" opens the **Confirm travel** FloatWindow:

```
Header "Confirm cruise" / "Confirm jump"                                   X
Selection "To  Hjalmar's Star"                                  3.754 ly
Field grid: Travel time · Arrival
WHAT HAPPENS (ordered, because it is the real swap sequence, research 09 §6):
 1. The game saves.  2. KSP switches to the Tracking Station.  3. Vessels around <star> are parked in the save.
 4. Time advances by <duration>.  5. <vessel> arrives near <star> and you return to flight.
muted "Revert to launch is not available after this."
[Engage cruise] Primary (Flex) [Cancel] Ghost (Flex)
```

While travelling, the tab shows Selection "En route to …", a progress bar, Remaining*, Speed, Elapsed* and Arrival, plus a Notice explaining that the vessel is a data-only traveller. Toasts: "Game saved", "Cruise engaged", "Arrived".

### 6.6 Settings (`SettingsPanel`, narrow; mirrors BM's card stack)

| Card | Contents |
|---|---|
| Galaxy | SEED: read-only TextField (`Interactable(false)`) + [Copy]; Badge "Locked" + muted "This save already has a galaxy. Start a new save to use another seed." STAR DENSITY: read-only TextField, muted "Set when this save was created, together with the seed." plus the current sector's star count |
| Map detail | Steppers: "Draw as clouds beyond" 512–3 072 ly; "Resolve stars within" 64–512 ly; "Show names within" 8–64 ly |
| Ground | "Rock collisions" chips Off / Boulders (default) / Rocks and boulders, muted "Which rocks vessels and kerbals can hit. Boulders are 1.2 m and up. Rocks are 0.4 m and up and stand at least 25 cm out of the ground; with them on, rock fields are rough ground, so drive slowly. Smaller stones never collide." and "A rock that appears inside a vessel stays passable until that vessel leaves." Takes effect at once, in flight too. Switch "Show collision shapes" (draws each rock's collision shape in green within 80 m; not saved) |
| Lists | "Live update rate" chips 4 / 5 / 8 / 10 Hz; Switch "Favorites first"; Switch "Open the galaxy map with this window" |
| About | `MOD VERSION`, `GENERATOR VERSION`, `POOL LAYOUT` rows (muted xs label left, FontSm value right), like BM's About card |

Settings that are part of the galaxy (seed, density, generator version) are stored in `PGGalaxyScenario`. Presentation settings (LOD distances, rate, switches) and rock collisions go in a per-install settings file (`PluginData/Settings.cfg`), not the save: rocks are not part of the galaxy, and like stock Planet Scatter they are a choice about this install.

### 6.7 Narrow layout (under about 760 px of canvas width)

KSP rarely runs this narrow. Small windows and UI scale above 150 % can, though, and the mockup models it. The panel takes the full width, detail replaces the list (with `< Back`), and the map is a strip above. In uGUI this is the same panel with `WantsWide` forced false and master-detail swapped for a stack.

---

## 7. Galaxy map and HUD

The map is not uGUI. It is a separate mode with its own camera and double-precision, camera-relative coordinates (07 §2 option 2, summary §3). The navigator draws over it on its canvas.

- **LOD, continuous, as in the mockup.**
  - Far: galaxy-scale nebula impostors (baked cubemap and quads).
  - Middle: one soft cloud per 64 ly sector, brightness from `SectorGenerator.ExpectedStarCountQ16`.
  - Near: individual stars as point sprites coloured by class and sized by class.
  - A sector resolves when both conditions hold: the camera scale is high enough, and the sector centre is within "Resolve stars within" of the map focus. The cloud cross-fades out as its stars fade in. Settings' "Draw as clouds beyond" moves the far/middle threshold.
- **Picking** is CPU-side in the map mode, against resolved sectors, within 8 px. A click on a star selects it (Galaxy tab, detail open). A click on a sector cloud flies there. A click on a galaxy cloud flies to a 1 200 ly view of it. Guard every map click with `EventSystem.current.IsPointerOverGameObject()` and with the navigator's own `PointerOverSidebar` (BM checks the panel, every open window and the toasts).
- **Markers** drawn by the map, not by uGUI:
  - current system: Primary ring;
  - selection: Foreground ring;
  - destination: dashed `status-info` ring plus a dashed line from the vessel;
  - travelling vessel: Primary diamond;
  - labels (FontXs, AccentForeground for favourites, muted for renamed stars) inside "Show names within".
- **HUD** (uGUI, same canvas, only while the map mode is active): breadcrumb, zoom −/+, "Current", layer z −/+, scale readout ("183 ly across"), class legend. It sits bottom-right above the stock app launcher, so it is clear of the toasts (top-right) and the panel (left).

---

## 8. Scenes

| Scene | Navigator window | Galaxy map | Travel tab | Notes |
|---|---|---|---|---|
| Main menu | no | no | no | no save, so no galaxy. Seed entry lives in new-game setup (open question 1) |
| Space Center | yes | yes | read-only (no active vessel) | toolbar button |
| Tracking Station | yes | yes | read-only | natural home for browsing; the swap transaction passes through here, so the window is hidden and input-locked while it runs |
| Flight | yes | yes (map mode) | yes | the only scene where travel can start |
| Flight map view | yes | yes | yes | entering the galaxy map leaves the stock map (`MapView.ExitMapView()`) |
| VAB / SPH | no | no | no | nothing to navigate; avoids fighting the editor for input |

- Toolbar: `ApplicationLauncher.AddModApplication` with `SPACECENTER | TRACKSTATION | FLIGHT | MAPVIEW`. Create it on `onGUIApplicationLauncherReady` and remove it on Unreadifying. Use ToolbarControl when present. BM uses `AppScenes.ALWAYS` (`GeneKermanMod.cs:1014`); we must not. Optional hotkey Alt+G.
- `GameEvents.onHideUI` / `onShowUI` → `SetHidden` (BM `GeneKermanMod.cs:366-367`). A Canvas ignores `uiHidden`, so without this the window appears in screenshots.
- The canvas survives scene loads (DontDestroyOnLoad). On scene change: `OnSceneChange` (refresh sprites, release locks, mark panels dirty) and the 6-tick text refresh BM runs after a scene change.

---

## 9. Input blocking

Use BM's approach. Click Through Blocker does nothing for uGUI. It only wraps IMGUI windows (07 §3; BM uses it only for its IMGUI `ConsentWindow` etc. via `GeneKerman/ClickThroughHelper.cs`).

1. `GraphicRaycaster` plus raycast-target backgrounds (panel, window, toast) stop clicks reaching other uGUI.
2. `InputLockManager.SetControlLock(LockMask, "PG_Navigator")` while the pointer is over the panel, any open window or a toast, or a drag started on one is still held (`SidebarController.UpdateInputLock`). BM's `LockMask` is `ALL_SHIP_CONTROLS | CAMERACONTROLS | CAMERAMODES | TIMEWARP | EDITOR_LOCK | EDITOR_UI | KSC_ALL | TRACKINGSTATION_ALL | ACTIONS_ALL`. Add `MAP_UI` for flight map view.
3. Text lock `"PG_NavigatorText"` = LockMask | `KEYBOARDINPUT | QUICKSAVE | QUICKLOAD` while one of our fields has focus. Typing "Hjalmar" into rename must not stage the vessel or quicksave.
4. Pause lock `"PG_NavigatorPause"` (`ControlTypes.PAUSE`) while anything of ours is open. Escape closes the topmost: window, then panel (`UpdateEscape`). It never acts while typing.
5. The galaxy map mode holds its own `"PG_GalaxyMap"` lock (`MAP_UI | CAMERACONTROLS`) for its whole lifetime, separate from the window's hover lock.
6. Release every lock on close, on hide (F2), on scene change and in `Destroy`. A leaked lock soft-bricks the game (`SidebarController` header, point 3).

---

## 10. Icons

| Icon | How | Status |
|---|---|---|
| Toolbar button, 38×38 (and 24×24 for Blizzy via ToolbarControl) | PNG in `GameData/ProceduralGalaxies/Textures/`. Mockup: green rounded square (Primary) with a PrimaryForeground spiral, matching BM's green `icon_toolbar.png` | to draw |
| Favourite star | `Sprites.Star` (SDF `IconShape.Star5`, `Sprites.cs:210`) | reuse |
| Recentre arrow | `Sprites.Arrow`, rotated toward the screen centre (`SidebarController.UpdateRecentre`) | reuse |
| Pips | `Sprites.Circle` via `El.Dot` | reuse |
| Sort direction (if added) | `Sprites.Arrow` rotated 0/180° | reuse |
| Close, back, zoom, steppers, copy | text captions `X`, `< Back`, `-`, `+`, `Copy`, as BM does | none needed |

BM's 146 px white PNGs (`Compose`, `Cross`, `Inbox`, `Refresh`, `Submit`, `TrashBin`, `Unlink`) are not used by its uGUI panels. They show BM's icon style (white, flat, centred glyph) if more are ever needed.

---

## 11. Formatting and copy rules (add to a `Fmt` copy)

- **KSP time.** 6-hour days and 426-day years. Durations show the two or three largest units: `85y 350d 4h`, `1d 5h 53m`, `12m 4s`. Dates are 1-based: `Y14, D203, 3:50:35`.
- **Distances.**
  - In-system: under 1 000 km → `412.3 km`; under 1 Gm → `842.113 Mm`; above → `13.5924 Gm`. Enough decimals that a live value visibly moves at 1 000× warp.
  - Interstellar: `3.754 ly` under 10 ly, `11.51 ly` under 1 000 ly, `26,412 ly` above.
  - Speeds: `53.7 km/s` and `44,953 km/s`; cruise speed as a fraction of c (`0.15 c`).
- **Mass and luminosity** as `0.71 Msun` and `1.07 Lsun`. Do not use ☉ (U+2609). It is inside the range `Fmt.Plain` strips (`Fmt.cs:100-103`, Misc Symbols) and is unlikely to be in KSP's font. Avoid U+2212 minus, because the map-node font lacks it (07 §6.14). Use ASCII `-`, which the catalogue names already use (`PG 12.-3.0-42`). Greek `ν` and `Δ` are in Noto Sans.
- **Catalogue names.** Stars use `StarRecord.CatalogName` (`PG <x.y.z>-<index>`). Bodies use the proposed scheme star + letter for planets (`PG 12.-3.0-17 c`) and + Roman numeral for moons (`PG 12.-3.0-17 c II`). See open question 3.
- **Copy.** Plain and direct, no emoji. A button says what it does ("Rename", "Set as travel destination", "Engage cruise"). A disabled button says why ("Resolve the checks above"). Toasts state what happened ("Renamed", "Destination set", "Arrived"). TMP rich text stays off on every label (`UIF.Label` sets `richText = false`), and player-entered names are shown verbatim.

---

## 12. Open questions

Decided (owner, 2026-11-30):
- **Seed and density are chosen at save creation and locked.** New-game settings has a "Procedural Galaxies" page (`GalaxyGameParameters`: star density 10–100 %, "Choose the galaxy seed" switch). With the switch on, a setup window on the first Space Center visit takes the seed as text (any text is hashed; a 16-digit hex code is used as is; blank picks one at random). Settings then shows both read-only.
- **UI code is copied from Boundless Missions** into `src/ProceduralGalaxies/UI/Framework`, relicensed MIT by its author, names unchanged.
- **Virtual lists get the thin scrollbar** from section 4.
- **Regions are generated** (`RegionMap`): core, named spiral arms with inner/middle/outer reaches, the rifts between arms, halo north/south, outer rim. Arm and core names come from the seed.
- **Body catalogue names** follow `Names`: planets `b`, `c`, ... by order from the star; moons `I`, `II`, ...
- **Cruise speed, jump cost and arrival ΔV** are set later during local development.

Still open:
1. **Z navigation.** Sectors are 3D. The map is top-down with a layer stepper. Do players need a side view or a 3D orbit camera for the galaxy map?
2. **Science per virtual body.** Renames are display-only (C3). If the opt-in VBID science keying ships, should the detail page show per-body science progress?
3. **Monospace digits.** Confirm on KSP's TMP build that `NotoSans-Regular SDF` figures are equal-width, or set `monospace` on numeric labels.

## Exception: the Tracking Station vessel list (owner, 2026-12-06)

The Tracking Station's vessel list is the one place that does not use this design system. It replaces stock's list
inside stock's own screen, so it is drawn with IMGUI in KSP's own skin and stock's Tracking Station sprites, to read as
stock: same row backgrounds, highlight and fonts as stock's list, stock's vessel-type toggles, info panel and Fly /
Recover / Terminate buttons around it. Copy rules (§11) still apply. See docs/double-pool-plan.md, step 4b.
