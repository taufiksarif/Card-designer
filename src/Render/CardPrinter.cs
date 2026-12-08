using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Runtime.InteropServices;

namespace CardStudio.Render;

/// <summary>A problem the person can fix (shown as a plain message, not as an error report).</summary>
public class UserError : Exception { public UserError(string message) : base(message) { } }

/// <summary>
/// Prints card pictures through standard Windows (GDI) printing, the way TeamWork prints job tags:
/// <list type="bullet">
/// <item>With a printer chosen for this computer, cards go straight to it: no Windows print dialog and no
/// "printing page 1" window. The printer driver's preferences (two-sided printing, ribbon …) can be saved once and are
/// used for every job. Without one, the Windows print dialog asks each time.</item>
/// <item>The printer's paper size is matched to the card: the same size, or the same size turned (printed landscape).</item>
/// <item>A per-computer position adjustment (mm) moves the card to the centre when a printer prints it off-centre.</item>
/// <item>Each side is drawn at the printer's own resolution while printing, one page per side, so every dot of the
/// picture lands on one printer dot, QR and barcode modules are whole dots, and long runs don't fill memory.</item>
/// </list>
/// </summary>
public static class CardPrinter
{
    public enum Result { Printed, Cancelled, Stopped }

    /// <summary>
    /// Follows and controls a run while it prints: how far it got, and "stop after this card". A stop always ends
    /// after the last side of a card, so fronts and backs stay paired, and ends the job normally: what was already
    /// sent still prints.
    /// </summary>
    public sealed class RunControl
    {
        public int PagesPerCard = 1;
        public Func<int, string> Label;          // card index → its card number, or "" (for the progress window)
        public volatile bool StopRequested;
        volatile int pagesSent;
        public int PagesSent => pagesSent;
        public int CardsSent => pagesSent / Math.Max(1, PagesPerCard);
        public event Action<int> PageSent;       // tests: a page went to the printer (its index)
        internal void Sent(int pages) { pagesSent = pages; PageSent?.Invoke(pages - 1); }
    }

    /// <summary>Where and how to print.</summary>
    public sealed class Target
    {
        public string Printer;              // null or empty: ask with the Windows print dialog
        public double OffsetX, OffsetY;     // mm, right / down
        public byte[] Preferences;          // saved driver settings (DEVMODE) for Printer, or null
        public double CardWidthMm = 85.6, CardHeightMm = 54;
        public string ToFile;               // tests: print to this file (e.g. with Microsoft Print to PDF)
    }

    public static List<string> InstalledPrinters()
    {
        try { return PrinterSettings.InstalledPrinters.Cast<string>().ToList(); }
        catch { return new(); }
    }

    /// <param name="page">Draws page i (0-based) at a resolution in dots per inch. The printer disposes each picture.</param>
    /// <param name="saturation">Ask the driver to colour-match with its saturation ("business graphics") table,
    /// which keeps flat colours strong; card printer drivers default to the paler photographic table.</param>
    public static Result Print(IWin32Window owner, int count, Func<int, int, Bitmap> page, string title, bool saturation, Target target, RunControl run = null)
    {
        run ??= new RunControl();
        if (count <= 0) throw new UserError("Nothing to print.");
        using var document = new PrintDocument { DocumentName = title, OriginAtMargins = false };
        bool direct = !string.IsNullOrWhiteSpace(target.Printer);
        if (direct)
        {
            document.PrinterSettings.PrinterName = target.Printer;
            if (!document.PrinterSettings.IsValid)
                throw new UserError($"The printer \"{target.Printer}\" is not installed on this computer.\n\nChoose the card printer again in Print cards → Printer.");
            ApplyPreferences(document, target.Printer, target.Preferences);
            if (target.ToFile != null) { document.PrinterSettings.PrintToFile = true; document.PrinterSettings.PrintFileName = target.ToFile; }
        }
        else
        {
            using var dialog = new PrintDialog
            {
                Document = document, UseEXDialog = true, AllowSomePages = false, AllowSelection = false, AllowPrintToFile = false,
            };
            if (dialog.ShowDialog(owner) != DialogResult.OK) return Result.Cancelled;
        }
        document.PrintController = new StandardPrintController();   // no "printing page 1" window: Card Studio shows its own
        // Always one copy: the pages are already one per card side, in order. Copies set in the driver's preferences or
        // the dialog would repeat each side (front, front, back, back), pairing fronts with fronts on a two-sided printer.
        document.PrinterSettings.Copies = 1;
        document.PrinterSettings.Collate = false;
        // Two-sided printing follows the run, not the saved preferences: pages are front, back, front, back … for
        // front and back, and front, front … for front only. Left two-sided, a front-only run would print card 2 on
        // the back of card 1; left one-sided, every back would come out as a card of its own.
        document.PrinterSettings.Duplex = DuplexFor(run.PagesPerCard, document.PrinterSettings.Duplex, CanDuplex(document.PrinterSettings));
        var (paper, landscape) = PickPaper(document.PrinterSettings.PaperSizes.Cast<PaperSize>(), target.CardWidthMm, target.CardHeightMm);
        if (paper != null) document.DefaultPageSettings.PaperSize = paper;
        document.DefaultPageSettings.Landscape = landscape;
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        if (saturation) SetIcmIntent(document, DMICM_SATURATE);

        // While the printer driver takes one page, the next is drawn on a background thread, so drawing and
        // spooling overlap. Pages are still drawn one at a time and in order (page() is never called twice at once).
        int next = 0;
        Task<Bitmap> ahead = null;
        int aheadIndex = -1, aheadDpi = 0;
        Bitmap Take(int i, int dpi)
        {
            Bitmap picture;
            if (ahead != null && aheadIndex == i && aheadDpi == dpi)
            {
                try { picture = ahead.GetAwaiter().GetResult(); }
                finally { ahead = null; }
            }
            else
            {
                Discard();
                picture = page(i, dpi);
            }
            if (i + 1 < count) { aheadIndex = i + 1; aheadDpi = dpi; ahead = Task.Run(() => page(i + 1, dpi)); }
            return picture;
        }
        void Discard()
        {
            if (ahead == null) return;
            try { ahead.GetAwaiter().GetResult()?.Dispose(); } catch { }
            ahead = null;
        }
        document.PrintPage += (s, e) =>
        {
            int dpi = Math.Clamp((int)Math.Round(Math.Max(e.Graphics.DpiX, e.Graphics.DpiY)), 150, 1200);
            using (var picture = Take(next, dpi)) DrawPage(e, picture, target.OffsetX, target.OffsetY);
            next++;
            run.Sent(next);
            bool stop = run.StopRequested && next % Math.Max(1, run.PagesPerCard) == 0;   // only between cards
            e.HasMorePages = next < count && !stop;   // one page per card side: every driver honours that, not all honour Copies
        };

        // The job runs on its own thread, so the progress window (with "Stop after this card") stays responsive.
        // Short jobs finish before the window would show, so it only appears for runs that take a while.
        Exception failure = null;
        var job = new Thread(() =>
        {
            try { document.Print(); }
            catch (Exception ex) { failure = ex; }
            finally { Discard(); }   // a cancelled or failed job leaves no drawing running
        }) { IsBackground = true, Name = "Card Studio printing" };
        job.SetApartmentState(ApartmentState.STA);
        job.Start();
        if (!job.Join(400))
            using (var window = new UI.PrintProgressForm(run, count, title, direct ? target.Printer : document.PrinterSettings.PrinterName, () => job.IsAlive))
                window.ShowDialog(owner);
        job.Join();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return next < count ? Result.Stopped : Result.Printed;
    }

    /// <summary>Two-sided printing for a run: off for front only; on for front and back, keeping the flip edge the
    /// driver's preferences chose (long edge when they were one-sided). A printer that reports no two-sided printing is
    /// left as it is (some card printer drivers keep it in their own settings).</summary>
    public static Duplex DuplexFor(int pagesPerCard, Duplex current, bool canDuplex) =>
        pagesPerCard <= 1 ? Duplex.Simplex
        : current is Duplex.Vertical or Duplex.Horizontal ? current
        : canDuplex ? Duplex.Vertical : current;

    static bool CanDuplex(PrinterSettings settings) { try { return settings.CanDuplex; } catch { return false; } }

    /// <summary>
    /// The printer's paper size for a card of w × h mm: the same size, or the same size turned (then printed
    /// landscape). Card printers list their card sizes (e.g. "CR80") in portrait. With no match, a custom size.
    /// </summary>
    public static (PaperSize paper, bool landscape) PickPaper(IEnumerable<PaperSize> papers, double w, double h)
    {
        int W = (int)Math.Round(w / 0.254), H = (int)Math.Round(h / 0.254);   // hundredths of an inch
        const int tol = 6;                                                      // about 1.5 mm
        bool Near(int a, int b) => Math.Abs(a - b) <= tol;
        var list = papers?.ToList() ?? new();
        var same = list.FirstOrDefault(p => Near(p.Width, W) && Near(p.Height, H));
        if (same != null) return (same, false);
        var turned = list.FirstOrDefault(p => Near(p.Width, H) && Near(p.Height, W));
        if (turned != null) return (turned, true);
        // no card size listed: a custom size, in portrait as drivers expect, turned for a landscape card
        return W > H ? (new PaperSize("Card", H, W), true) : (new PaperSize("Card", W, H), false);
    }

    static void DrawPage(PrintPageEventArgs e, Bitmap picture, double offsetXmm, double offsetYmm)
    {
        var g = e.Graphics;
        // Work in the printer's own pixels, so each picture pixel lands on exactly one printer dot.
        g.PageUnit = GraphicsUnit.Pixel;
        float dotsX = g.DpiX / 100f, dotsY = g.DpiY / 100f;   // page sizes are in 1/100 inch
        // Draw over the whole physical card: undo the printer's hard margins, add this computer's adjustment, fill the page.
        g.TranslateTransform((float)Math.Round(-e.PageSettings.HardMarginX * dotsX + offsetXmm / 0.254 * dotsX),
                             (float)Math.Round(-e.PageSettings.HardMarginY * dotsY + offsetYmm / 0.254 * dotsY));
        int width = (int)Math.Round(e.PageBounds.Width * dotsX), height = (int)Math.Round(e.PageBounds.Height * dotsY);
        if ((width > height) != (picture.Width > picture.Height))
        {
            // The driver kept the other orientation: turn the picture to fit.
            g.TranslateTransform(width, 0);
            g.RotateTransform(90);
            (width, height) = (height, width);
        }
        using var exact = FitExactly(picture, width, height);
        exact.SetResolution(g.DpiX, g.DpiY);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(exact, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
    }

    /// <summary>The page for the printer: the picture dot for dot when the page is its size or only a few dots
    /// bigger or smaller, otherwise resized with high-quality filtering.</summary>
    /// <remarks>Drivers give paper sizes in whole hundredths of an inch, so a card's page is rarely exactly the size it
    /// was drawn at: 54 mm is 212.6 hundredths, listed as 213, so a CR80 page is 639 dots high at 300 dpi for a card
    /// drawn 638 high. Resizing by that one dot blurred every edge (barcodes, QR codes, text), and black edges that were
    /// no longer pure black printed with the colour panels instead of the black one. A difference that small (well
    /// under 0.5 mm) is made up by repeating the edge rows and columns, or by trimming them, centred.</remarks>
    public static Bitmap FitExactly(Bitmap source, int width, int height)
    {
        width = Math.Max(1, width); height = Math.Max(1, height);
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.White);
        int dx = width - source.Width, dy = height - source.Height;
        if (Math.Abs(dx) <= Slack(width) && Math.Abs(dy) <= Slack(height))
        {
            int ox = dx / 2, oy = dy / 2;   // centred; negative trims
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(ox, oy, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            g.Flush();
            FillEdges(bitmap, Math.Max(0, ox), Math.Max(0, oy), Math.Min(width, ox + source.Width) - 1, Math.Min(height, oy + source.Height) - 1);
            return bitmap;
        }
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);   // no pale fringe along the card edges
        g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        return bitmap;
    }

    /// <summary>How many dots a page may differ from the picture and still take it dot for dot: about 1 %.</summary>
    static int Slack(int size) => Math.Max(4, size / 100);

    /// <summary>Fills the dots outside the copied picture (left, top, right, bottom are the picture's first and last
    /// dots on the page) with its nearest edge row or column, so a card's background reaches the page edge.</summary>
    static void FillEdges(Bitmap b, int left, int top, int right, int bottom)
    {
        if (left == 0 && top == 0 && right == b.Width - 1 && bottom == b.Height - 1) return;
        var rect = new Rectangle(0, 0, b.Width, b.Height);
        var d = b.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
        try
        {
            int stride = d.Stride;
            var bytes = new byte[stride * b.Height];
            Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
            for (int y = 0; y < b.Height; y++)
            {
                int from = Math.Clamp(y, top, bottom);
                if (from != y) Buffer.BlockCopy(bytes, from * stride, bytes, y * stride, b.Width * 3);
            }
            for (int y = 0; y < b.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < left; x++) Buffer.BlockCopy(bytes, row + left * 3, bytes, row + x * 3, 3);
                for (int x = right + 1; x < b.Width; x++) Buffer.BlockCopy(bytes, row + right * 3, bytes, row + x * 3, 3);
            }
            Marshal.Copy(bytes, 0, d.Scan0, bytes.Length);
        }
        finally { b.UnlockBits(d); }
    }

    // ── The printer driver's own settings (DEVMODE) ──

    const int DMICM_SATURATE = 1, DM_ICMINTENT = 0x01000000;
    const int DEVMODE_SIZE = 68, DEVMODE_EXTRA = 70, DEVMODE_FIELDS = 72, DEVMODE_ICMINTENT = 192, DEVMODE_PUBLIC_SIZE = 196;   // offsets in DEVMODEW
    const int DM_OUT_BUFFER = 2, DM_IN_PROMPT = 4, DM_IN_BUFFER = 8, IDOK = 1;

    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);
    [DllImport("winspool.drv")] static extern bool ClosePrinter(IntPtr printer);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode)] static extern int DocumentProperties(IntPtr hwnd, IntPtr printer, string device, IntPtr output, IntPtr input, int mode);

    /// <summary>
    /// Opens the printer driver's own Preferences window (two-sided printing, ribbon, colour …), starting from the
    /// saved settings. Returns the new settings to keep, or null when it was cancelled.
    /// </summary>
    public static byte[] EditPreferences(IWin32Window owner, string printerName, byte[] saved)
    {
        if (!OpenPrinter(printerName, out var printer, IntPtr.Zero)) throw new UserError($"The printer \"{printerName}\" can't be opened.");
        IntPtr input = IntPtr.Zero, output = IntPtr.Zero;
        try
        {
            int size = DocumentProperties(IntPtr.Zero, printer, printerName, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) throw new UserError($"The driver of \"{printerName}\" has no preferences to change.");
            input = Marshal.AllocHGlobal(size); output = Marshal.AllocHGlobal(size);
            if (Usable(saved, printerName, size)) Marshal.Copy(saved, 0, input, saved.Length);
            else if (DocumentProperties(IntPtr.Zero, printer, printerName, input, IntPtr.Zero, DM_OUT_BUFFER) < 0) throw new UserError("The printer's settings can't be read.");
            int r = DocumentProperties(owner?.Handle ?? IntPtr.Zero, printer, printerName, output, input, DM_IN_BUFFER | DM_IN_PROMPT | DM_OUT_BUFFER);
            if (r != IDOK) return null;
            var bytes = new byte[size];
            Marshal.Copy(output, bytes, 0, size);
            return bytes;
        }
        finally
        {
            if (input != IntPtr.Zero) Marshal.FreeHGlobal(input);
            if (output != IntPtr.Zero) Marshal.FreeHGlobal(output);
            ClosePrinter(printer);
        }
    }

    /// <summary>Saved settings fit this printer when they name it and have the size its current driver expects.</summary>
    static bool Usable(byte[] devmode, string printerName, int expectedSize)
    {
        if (devmode == null || devmode.Length < DEVMODE_PUBLIC_SIZE || devmode.Length != expectedSize) return false;
        int size = BitConverter.ToUInt16(devmode, DEVMODE_SIZE), extra = BitConverter.ToUInt16(devmode, DEVMODE_EXTRA);
        if (size + extra != devmode.Length) return false;
        var name = System.Text.Encoding.Unicode.GetString(devmode, 0, 64).TrimEnd('\0');
        return printerName.StartsWith(name, StringComparison.OrdinalIgnoreCase) && name.Length > 0;
    }

    static int DriverSize(string printerName)
    {
        if (!OpenPrinter(printerName, out var printer, IntPtr.Zero)) return -1;
        try { return DocumentProperties(IntPtr.Zero, printer, printerName, IntPtr.Zero, IntPtr.Zero, 0); }
        finally { ClosePrinter(printer); }
    }

    /// <summary>Whether saved driver settings still fit the installed driver (none saved: they do).</summary>
    public static bool PreferencesFit(string printerName, byte[] devmode) =>
        devmode == null || string.IsNullOrWhiteSpace(printerName) || Usable(devmode, printerName, DriverSize(printerName));

    /// <summary>Uses the saved driver settings for this job. Saved settings that no longer fit the driver (updated or
    /// reinstalled) stop the job: printing with the driver's defaults instead would quietly change the ribbon,
    /// colour and other settings the cards were set up with.</summary>
    static void ApplyPreferences(PrintDocument document, string printerName, byte[] devmode)
    {
        if (devmode == null) return;
        if (!Usable(devmode, printerName, DriverSize(printerName)))
            throw new UserError($"The saved Preferences of \"{printerName}\" no longer fit its driver (it was updated or reinstalled), so its ribbon, colour and other settings would not be used.\n\nChoose Preferences… in Print cards, check the settings and choose OK to save them again.");

        var handle = GlobalAlloc(0x0042 /* GHND */, (UIntPtr)devmode.Length);
        if (handle == IntPtr.Zero) return;
        try
        {
            var p = GlobalLock(handle);
            Marshal.Copy(devmode, 0, p, devmode.Length);
            GlobalUnlock(handle);
            document.PrinterSettings.SetHdevmode(handle);
            document.DefaultPageSettings.SetHdevmode(handle);
        }
        finally { GlobalFree(handle); }
    }

    /// <summary>Sets the colour-matching rendering intent in the job's settings (everything else is kept).</summary>
    static void SetIcmIntent(PrintDocument document, int value)
    {
        IntPtr handle = document.PrinterSettings.GetHdevmode(document.DefaultPageSettings);
        try
        {
            IntPtr devmode = GlobalLock(handle);
            try
            {
                if (Marshal.ReadInt16(devmode, DEVMODE_SIZE) < DEVMODE_PUBLIC_SIZE) return;   // an old DEVMODE without ICM fields
                Marshal.WriteInt32(devmode, DEVMODE_FIELDS, Marshal.ReadInt32(devmode, DEVMODE_FIELDS) | DM_ICMINTENT);
                Marshal.WriteInt32(devmode, DEVMODE_ICMINTENT, value);
            }
            finally { GlobalUnlock(handle); }
            document.PrinterSettings.SetHdevmode(handle);
            document.DefaultPageSettings.SetHdevmode(handle);
        }
        finally { GlobalFree(handle); }
    }

    /// <summary>A short description of the saved preferences (shown in the print window). Two-sided printing is not
    /// part of it: each run sets that from its sides.</summary>
    public static string Describe(byte[] devmode) => devmode == null || devmode.Length < 96 ? "driver defaults" : "saved";
}
