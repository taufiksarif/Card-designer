# Card Studio - project notes for Claude

Card Studio is the user's portable Windows card designer and printer (ID cards, jumper tags). Since version 2 it is a native C# .NET 8 WinForms app in `src/`, published as one self-contained `CardStudio.exe` like the TeamWork project (`C:\Claude\TeamWork`). The earlier web/Electron version (`index.html`, `app.js`, `electron/`, …) is still in the repository for reference.

## Build / test
- Use `C:\Program Files\dotnet\dotnet.exe` (SDK 9/10 there build the net8.0 target).
- Build: `dotnet build src -c Debug`. Publish: `dotnet publish src -c Release -o dist` (close CardStudio.exe first; `dist/` is git-ignored and holds the user's `Card Studio Data`).
- Tests (scratch folders only): `CardStudio.exe --selftest <dir>`, `--interact <dir>` (drives the real window), `--shots <dir>` (PNG of every window at 1366 × 728). Check the shots after any UI change. Set `CARDSTUDIO_SCALE=1.5` to run `--interact` and `--shots` as on a 150 % display. `--bench <dir>` times dragging, drawing a side, printing to PDF, the print preview and autosave on a busy design (use the Release build); `--probe <dir>` counts Properties rebuilds per click.
- Speed: pictures are cached once per drawn size (`Images.Resampled`), text layout per thread, the drawn card between changes (`CardCanvas.DesignChanged`), the layers under/over a dragged item, and the next print page is drawn while one spools. The preview and the printer draw on background threads, so renderer caches are per thread or locked. Picture caches are keyed by the string object: never re-create a picture string (e.g. by cutting it out of url("…")).
- Display scaling: windows are laid out in 100 % pixels and scaled once (`Dpi.Scale`, `Dpi.ScaleForm`); anything made or measured after that (Properties fields, hand-drawn offsets, resize handlers) must use `Dpi.S`. Number fields and drop-downs are `NumBox` / `ChoiceBox`, which ignore the wheel unless focused.

## Conventions
- The file format must stay compatible with the web version's project and `.cardtemplate.json` files (`Model/Project.cs`): element x/y/w/h in a 520 × 328 unit grid, font sizes and radii in "canvas px" (`Card.CanvasSize`). Native-only fields (stroke, strokeWidth, fill2, gradientAngle, frame, cropZoom/X/Y) are only written when set; the web version keeps and ignores them.
- Data merge (`Model/Merge.cs`): `DataSource` rows fill `{{Column}}` via `Numbering.ElementValue(..., column)`; a picture item whose text is `{{Column}}` takes its picture per row (`CardRenderer` `pictureOf`). Print history: `Model/PrintHistory.cs` (print-history.jsonl).
- One renderer (`Render/CardRenderer.cs`) draws the editor, the print preview and the printed pages, so screen and print match. Keep it that way.
- The user's screen is 1366 × 768: the main window and every dialog must fit 1366 × 728.
- The look is TeamWork's "glass" style, ported into `UI/Theme.cs`: `BackdropPanel`, `GlassCard`, `SurfaceCard`, `GlassScroll`, `GlassForm` (off-screen drawing while big changes happen), pill `FlatButton`s, `Segmented` bars, `GlassSlider`. Themes: System, Light, Dark, Sunrise, Sunset (`Theme.Mode`, saved by name in settings.json). Never hard-code colours: use the `Theme.*` palette; new windows derive from `GlassForm` and call `Theme.Apply`. Check `--shots` in all four themes after UI changes.
