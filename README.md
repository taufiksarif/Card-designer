# Card Studio

Card Studio is a portable Windows app for designing and printing cards. Design both sides of a card, then print one card or a run of cards numbered in sequence (JTG001, JTG002, JTG003 …) through the printer driver installed on your computer. It works offline and needs no account, installation or administrator rights.

Version 2 is a native Windows app (C# .NET 10, WinForms) packed into one self-contained file, `CardStudio.exe`. It needs nothing else installed: no .NET, no browser engine, no helper programs.

## User manual (F1)

Press **F1** in any Card Studio window (or choose **Help → User manual**) to open the manual in your browser, at the topic for what you are doing: the selected item, fill-in mode, the print dialog, a run being continued, the library … It covers every part of the app step by step, has a contents list and a search box (press **/** to jump to it), and prints cleanly. It is built into `CardStudio.exe` (`src/Help/Manual.html`), so it always matches the version you use.

## Run Card Studio

Copy `CardStudio.exe` anywhere you can write to (Desktop, Documents, a USB stick) and double-click it.

Your designs, settings and templates are saved in a `Card Studio Data` folder next to the exe, so they move with it. The autosaved design keeps its pictures as files in `Card Studio Data\Pictures` (each picture once), so autosave stays small and fast. If that folder can't be written to, the app saves to `%APPDATA%\Card Studio` instead. Use **Save project** to keep a project file as a backup or to move a design to another computer, and **Open** to load it.

Project files (`.json`) and template files (`.cardtemplate.json`) are the same format as the earlier web/Electron version (version 1, removed from the repository in 2.1; it is still in the git history), so designs move both ways. To bring a design over from the earlier version, use **Save project** there and **Open** here.

The app isn't code-signed, so the first time you run it, Windows SmartScreen may show "Windows protected your PC". Choose **More info → Run anyway**.

## Build on Windows

| Requirement | Notes |
| --- | --- |
| Windows 10 (version 1809 or newer) or 11, 64-bit | |
| .NET SDK 10 or newer | The project targets .NET 10 (`net10.0-windows10.0.19041.0`, long-term support until November 2028); .NET 8 is no longer supported and its SDK can't build it. Check with `dotnet --list-sdks`. |
| Internet connection | First build only, to download the QRCoder and ZXing.Net packages, the .NET runtime packs and the Windows SDK projection (used for face detection) (skipped if they are already in the NuGet cache). |

Build and try it:

```
dotnet build src -c Debug
src\bin\Debug\net10.0-windows10.0.19041.0\win-x64\CardStudio.exe
```

Publish the single file:

```
dotnet publish src -c Release -o dist
```

This writes `dist\CardStudio.exe` (about 195 MB on .NET 10: uncompressed and compiled ahead of time for a fast start, the same settings as TeamWork; about 65 MB of it is the Windows SDK projection for face detection). Close Card Studio before publishing. Publishing leaves `dist\Card Studio Data` alone.

### Releases on GitHub

`.github/workflows/release.yml` builds `CardStudio.exe` on GitHub's Windows machine, runs the self-test, and attaches the exe to a GitHub Release. To make a release, set `<Version>` in `src/CardStudio.csproj`, commit, and push a tag with that version:

```
git tag v2.1.0
git push origin v2.1.0
```

The release then appears on the repository's **Releases** page with `CardStudio.exe` to download. **Actions → Build and release → Run workflow** builds the exe without making a release (it is in the run's artifacts).

### Tests

The exe has non-interactive test modes. Run them with a scratch folder, never your real data folder:

- `CardStudio.exe --selftest <scratch dir>`: file format (including the web version's template), card numbering, QR and barcode encoding, rendering, storage, print checks, and a real 4-page print to PDF when Microsoft Print to PDF is installed. Writes `selftest.log`.
- `CardStudio.exe --interact <scratch dir>`: drives the real window with mouse and key messages: select, drag, resize, rotate, undo/redo, typing, Delete, arrow keys, autosave. Writes `interact.log`.
- `CardStudio.exe --shots <out dir>`: renders the main window (light, dark, Sunrise, Sunset, empty), the print dialog and the template window to PNG at 1366 × 728, and lists anything cut off in `cut-off.txt`; add `light`, `dark`, `sunrise` or `sunset` for one theme only. With `CARDSTUDIO_SCALE=1.5` set, `--shots` and `--interact` run as on a 150 % display.
- `CardStudio.exe --render <project.json> <out dir>`: draws both sides of a project at 300 DPI.
- `CardStudio.exe --bench <scratch dir>`: times dragging, drawing a side, printing to PDF, the print preview and autosave on a busy design with two large photos.
- `CardStudio.exe --make-icon <out.ico>`: redraws `src/Assets/CardStudio.ico` (sizes 16 to 256 px, each drawn on its own). The icon is drawn as vectors in `src/UI/AppIcon.cs`: the ID card artwork on its own, a rounded rectangle with nothing behind it.
- `CardStudio.exe --icon-png <out.png> <size>`: the icon as a PNG at any size (`src/Assets/CardStudio-1024.png` is the 1024 px master).

## Design a card

1. Choose a preset under **Card setup → Card size**, or enter a custom width and height in millimetres. Use **Landscape** or **Portrait** to swap the orientation.
2. Switch between **Front** and **Back** to design each side.
3. Use **Add** to add text, pictures, QR codes, card numbers (**No.**), barcodes or shapes. Select an item to change it in **Properties** on the right.
4. On the card:
   - **Move:** drag (Shift keeps to one direction). Items **snap** to the card's edges and centre, the 3 mm safe area, and other items' edges and centres, with pink guide lines; hold **Alt** to place freely.
   - **Resize:** drag the square handles (Shift on a corner keeps the proportions; dragged edges snap too). **Rotate:** drag the round handle (Shift: 15° steps).
   - **Select several:** Shift- or Ctrl-click items (on the card or in **Layers**), or drag a box from empty card space. Drag any of them to move them all.
   - **Type on the card:** double-click a text item (or select it and press Enter). Escape or Ctrl+Enter finishes.
   - **Frame a photo:** double-click a picture, then drag the picture inside its frame and turn the wheel to zoom it. Enter finishes.
   - **Right-click** for cut, copy, paste, duplicate, delete, lock, and bring forward / send back.
5. **Properties** for one item: text (font, size, colour, bold, italic, underline, strikethrough, alignment, **outline**, **Shrink to fit**: a long name gets smaller until it fits its box instead of being cut off); shapes (fill, **gradient** to a second colour at any angle, **outline**, corner radius); pictures (fit, **frame: rectangle, rounded or circle**, zoom and position inside the frame, **border**). **Size & position** sets width, height, left and top in millimetres, the angle and the opacity; **Align to card** places the item at an edge or the centre.
6. Properties for **several items**: line them up with each other (left, centre, right, top, middle, bottom), **spread them evenly** across or down, give them the same width or height, lock or unlock them all.
7. **Lock** keeps an item from moving or resizing; its content can still be changed. The **Layers** list shows every item, top first; click the padlock to lock or unlock, and use ▲ ▼ (or Ctrl+] / Ctrl+[, with Shift for top / bottom) to change the stacking order.
8. Under **Background**, pick a colour or a picture for the current side. With a picture, choose **Fill card** (cover, crop the edges) or **Fit image** (show all).

**Zoom:** Ctrl + wheel over the card (25–400 %), the slider in the status bar, or **Fit** (Ctrl+0). A card larger than the view scrolls with the wheel (Shift + wheel: across), the middle mouse button, or Space + drag. **Safe area** shows or hides the dotted 3 mm safe area.

**Rulers and grid:** millimetre rulers run along the card's top and left edges, with a marker where the pointer is; the status bar shows the pointer's position in mm. **Grid** in the status bar shows a 5 mm grid (1 mm when zoomed in), and dragged items snap to it as well.

**Photo tools:** for a picture, **Photo** in Properties sets **Brightness** and **Contrast** (−100 to 100) and **B & W**. **☺ Fit the face** finds the face in the photo with Windows' own face detection (on this computer, nothing is uploaded) and frames it: the picture fills the frame, with the face centred and at a passport-like size. Change it afterwards by double-clicking the picture.

### Fonts and the library

Choose **Library** in the toolbar for things you use in every design. It is kept in `Card Studio Data\Library`, so it travels with the app.

- **Pictures and logos**: **Add picture…**, then **Insert** one into the current side. A picture already on a card can be added with **Add to library** in its Properties.
- **Fonts**: **Add font…** takes a .ttf or .otf file (for example your company's font). It appears in every font list, also as **Add font…** at the bottom of the list. A design that uses it keeps a copy of the font, so it looks and prints the same on a computer that doesn't have it.
- **Brand colours**: up to 16 colours that appear as the custom colours in every colour picker. Right-click one to remove it.

### Fill-in mode for staff

Fill-in mode lets someone print personalised cards without being able to change the design by accident.

1. Design the card, then select each item staff should fill in (for example the name, the department and the photo) and choose **Fill-in field** in its Properties. Fields show a dashed outline.
2. Choose **✎ Fill-in** in the top bar. Properties becomes a short **Fill in the card** form with just those fields. Everything else is locked: the other items can't be selected or moved, and the card setup, Add buttons, layers and editing shortcuts are put away.
3. Staff type into the form (or double-click a field on the card). For a photo field, **Choose photo…** (or double-click the photo) picks a picture and frames the face automatically. Then **Print cards** as usual.

Fill-in mode is saved with the design, so a design saved in fill-in mode opens in it. Choose **✎ Fill-in on** again to go back to designing.

**Copy and paste:** Ctrl+C / Ctrl+X / Ctrl+V copy items with their pictures, also to the other side, another design or another copy of Card Studio; text copied from another program pastes as a text item. Ctrl+A selects everything on the side.

The look is the same "glass" style as TeamWork: frosted panels over a soft colour backdrop. **Theme** in the top bar picks **Same as Windows**, **Light**, **Dark**, or the gradient themes **Sunrise** (light) and **Sunset** (dark).

Ctrl+Z undoes and Ctrl+Y (or Ctrl+Shift+Z) redoes, back through the whole session, including **New**, **Open** and loading a template.

Pictures can be PNG, JPEG, BMP, GIF or TIFF. Photos taken sideways are turned upright. The original picture is kept for printing.

## Templates

Choose **Templates** to see every built-in and saved template as a picture of its card, and load one, such as **Sample** (a blank CR80 card with a purple-to-orange side bar on the front and an empty back), or to save the current design as a template. Saved templates go into `Card Studio Data\Templates` unless you choose another folder (for example a shared folder). Sample's 1011 × 638 px side-bar picture is `templates/jumper-tag-front.png`, embedded in the exe; built-in templates are in `src/Model/Templates.cs`. The earlier Jumper Tag design is kept there for the self-test only.

## Print cards

Choose **Print cards** in the top bar (or the shortcut at the bottom right). The print dialog has four settings:

- **Card number**: the number for the first card, for example `JTG001`. The last group of digits counts up and keeps its leading zeros: `JTG001`, `JTG002` … `JTG999`, `JTG1000`. Letters or symbols after the digits stay as they are (`JTG001-X`, `JTG002-X`). The number can include `{{Year}}`, `{{YY}}`, `{{Month}}` or `{{Day}}`, so `JTG{{YY}}-001` prints as `JTG26-001`.
- **Quantity**: 1 card by default, up to 500 numbered in sequence.
- **Sides**: **Front only**, or **Front and back**.
- **Colour**: **Vivid** (default) strengthens colours and slightly deepens mid-tones, because dye-sublimation card printers print paler than a screen shows. **Extra vivid** does more of both. Both keep each colour's hue and ask the printer driver to colour-match with its saturation ("business graphics") setting. **As designed** prints the colours unchanged with the driver's own setting. Near-black text and codes always print as pure black, which card printers can print with the sharp black (K) ribbon panel.

The dialog shows the first card (and the last one, for a run) exactly as it will print, and checks the design first: blank sides, content outside the card edge, pictures that can't be read, barcodes that can't be encoded, QR codes with too much content, and placeholders that won't be filled in.

After printing, Card Studio asks whether the cards printed correctly. **All printed** moves the card number on (after `JTG001` to `JTG005`, the next number is `JTG006`); **None printed** keeps the same number so you can print those cards again. The next number is remembered between sessions. To reprint a damaged card, type its number and print 1 card.

### Stopping and continuing a run

While a run prints, a window shows which card is going to the printer and how far the run is. **Stop after this card** (or Esc) ends the run after the card being printed, front and back, and sends no more; what was already sent still prints. Use it when the ribbon or the cards run out.

After a run (stopped or not), **Some printed…** asks for the last card that printed correctly. The card number moves on to the card after it, and the print dialog stays open with only the cards that are left (**Continue the run**), or, with a spreadsheet, from the next row. The print history records how much of each run printed (for example "3 of 5 printed correctly, 2 to print").

To put the card number on a card, add a **No.** item, use `{{CardNo}}` in a text, QR or barcode item, or add a **Barcode** (a Code 128 barcode of `{{CardNo}}` by default). A barcode's **Type** in Properties can be **Code 128**, **Code 39** (asset tags), **EAN-13** (12 digits plus the check digit), **Data Matrix** (a small square code for any text) or **PDF417** (a wide code for a lot of text, as on ID cards). Like QR codes, every barcode prints with each module on whole printer dots; the self-test prints each type and reads it back with a scanner library. Text can also use `{{Year}}`, `{{YY}}`, `{{Month}}`, `{{Day}}` and `{{Today}}`, filled in with the date of printing. Placeholder names ignore case and punctuation: `{{Card No}}` and `{{card_no}}` work too.

### Data merge: one card per spreadsheet row

In **Print cards → Data merge**, choose **Spreadsheet…** and pick an Excel (.xlsx) or CSV file whose first row holds the column names. Each row becomes one card, numbered in sequence as usual; **Rows … to …** picks part of the sheet (up to 500 cards per run).

- In a text, QR or barcode item, `{{Column name}}` shows that column, e.g. `{{First name}} {{Last name}}`. Names ignore case, spaces and punctuation, so `{{First name}}` matches a column called `FIRST_NAME`. A column wins over a date placeholder of the same name.
- For photos, select a picture item and type `{{Photo}}` (any column name) in **Picture from spreadsheet column**. Each card then shows the picture file named in that column: a file name next to the spreadsheet, or a full path. Rows without a file keep the design's picture.
- The preview shows the first and last cards of the run with their rows, and the checks report placeholders that match no column and photo files that can't be found.

### Database: the Jumper log and the requests

**Database** in the top bar works on two shared Excel workbooks in OneDrive, which stay the master copy: the **Jumper log** (one row per tag: No, Serial Number, Name, 8ID, Dept, Type, Status, date) and the **Jumper request** workbook (the form responses, by Id). Choose them once per computer with **Workbooks…**.

- The page reads the files itself (or, while a workbook is open in Excel on this computer, what Excel holds) and writes every change through Excel, so OneDrive's co-authoring merges it with other people's. Rows are found by serial or Id, columns by heading; a cell is changed only if it still holds what you saw, and a serial on two rows or a formula cell is never written. A change waiting for Excel shows in amber and is kept until Excel takes it; while Card Studio is open, waiting changes are tried every minute, also with the Database window closed. A change the workbook lost (Excel closed without saving) is written again.
- **Make tags and print** (Requests page) adds a log row per jumper on the next serials (after JTR99 comes JTS01), as "tag created", writes the serial range into the request and sets it to "tag created", then opens the print dialog. **Add rows…** adds tags without a request.
- Printing log rows works as before: each card shows its row's Serial Number. The tags that printed correctly become **Issued**, dated, and a request becomes **Completed** when all its tags are issued.
- **Check workbooks…** lists what doesn't fit between the two (serials on two rows, No out of sequence, other spellings, request serials missing from the log, finished requests not marked) and fixes the ones it can.

### Error log

Unexpected errors are written to `CardStudio.errors.txt` in the data folder (**Help → About Card Studio → Error log**). Nothing is ever sent.

### Print history

Every run is kept in **Print cards → History…**: when, which design, which card numbers (or spreadsheet rows), the sides, the printer, and whether you said the cards printed correctly. Choose a run and **Print again** to put its card number, quantity and sides back in the print dialog. The log is `print-history.jsonl` in the data folder.

### Printer on this computer

Printing works like TeamWork's job tags. In **Print cards → Printer on this computer**, choose the card printer once; from then on cards go straight to it, without the Windows print dialog and without a "printing page 1" window. Each computer keeps its own choice (the data folder can travel on a USB stick), so the same copy of the app can print to a different printer on each computer. Leave it on **Ask each time** to choose in the Windows print dialog instead.

- **Preferences…** opens the printer driver's own settings (two-sided printing, ribbon, colour …) and keeps them for this computer, so every job uses them. For **Front and back**, turn on two-sided printing there (card printers such as the Heidi CP55 set this in their own driver settings); otherwise each side prints on a separate card. The window shows whether the saved preferences are two-sided.
- **Position (mm)** moves the printed card right and down (minus: left and up) in 0.5 mm steps, for printers that print slightly off-centre. Check it with **Print alignment test**, which prints a front and a back page with corner and centre targets in different colours.
- The printer's paper size is matched to the card: the printer's own card size (e.g. CR80, listed upright and turned for a landscape card), or a custom size when the printer doesn't list one.
- If the chosen printer is not installed (another computer, or it was removed), Card Studio says so and nothing prints.

### How printing works

Card Studio draws each side on white at the printer's own resolution while printing, one page per side, in order: front, back, front, back … through standard Windows (GDI) printing, which card printer drivers handle reliably. Every picture dot lands on one printer dot, and QR and barcode modules are whole printer dots, so codes stay sharp and scan. Pages are drawn one at a time, so long runs don't fill memory. The editor, the print preview and the printer all use the same drawing code, so what you see is what prints.

## Source layout

- `src/` — the native app (`CardStudio.csproj`).
  - `Model/` — the design (`Project.cs`, the file format), card numbers and placeholders (`Numbering.cs`), the data folder and settings (`Storage.cs`), templates (`Templates.cs`), the library (`Library.cs`).
  - `Render/` — card drawing for screen and print (`CardRenderer.cs`), fonts (`Fonts.cs`, DM Sans and Manrope embedded, plus added fonts), pictures (`Images.cs`), face framing (`FaceFit.cs`), QR and Code 128 (`Codes.cs`), the other barcode types (`Barcodes.cs`), printing (`CardPrinter.cs`).
  - `UI/` — the main window (`MainForm.cs`), the card canvas (`CardCanvas.cs`), the print, printing-progress, template, history, library and about windows, the manual (`Manual.cs`), and the theme and controls (`Theme.cs`).
  - `Help/Manual.html` — the user manual, embedded into the exe.
  - `SelfTest.cs` — the test modes.
- `fonts/`, `templates/` — font files and template pictures, embedded into the exe.
- `src/TestData/` — the earlier web version's built-in template, so the self-test checks its files still open.
- `.github/workflows/release.yml` — builds `CardStudio.exe` on GitHub for each release (see below).

## Notes

- Designs are kept on this computer only. They are not uploaded anywhere.
- QR codes use [QRCoder](https://github.com/codebude/QRCoder) (MIT); Code 39, EAN-13, Data Matrix and PDF417 use [ZXing.Net](https://github.com/micjahn/ZXing.Net) (Apache 2.0). Font licences: `fonts/DM-Sans-OFL.txt` and `fonts/Manrope-OFL.txt`.
