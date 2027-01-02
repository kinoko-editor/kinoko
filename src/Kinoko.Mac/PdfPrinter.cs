using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kinoko.Markdown;
using static Kinoko.Mac.NativeApp;

namespace Kinoko.Mac;

/// <summary>印刷用の文書を、WebKitの印刷機能でPDFにする。印刷は、そのPDFをmacOS標準の印刷画面へ渡す。</summary>
internal static partial class PdfPrinter
{
    private const double NumberSize = 9;
    private const string Library = "/usr/lib/libobjc.dylib";
    private const string Graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string Text = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    // 合成済みの透明度を先頭に置く、32ビットのBGRA。
    private const uint BgraFormat = 2 | 2 << 12;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static TaskCompletionSource<bool>? _running;
    private static nint _listener;

    /// <summary>印刷する範囲の幅。表の列の幅を、印刷と同じ幅で測るために使う。単位はWeb画面の点。</summary>
    public static double GetContentWidth(PrintLayout layout) => (layout.PaperMm.Width - layout.MarginMm[1] - layout.MarginMm[3]) / 25.4 * 96;

    /// <summary>印刷する範囲の高さ。1ページに収まらない結合を分けるために使う。単位はWeb画面の点。</summary>
    public static double GetContentHeight(PrintLayout layout) => (layout.PaperMm.Height - layout.MarginMm[0] - layout.MarginMm[2]) / 25.4 * 96;

    public static Size GetPaper(PrintLayout layout) => new(ToPoints(layout.PaperMm.Width), ToPoints(layout.PaperMm.Height));

    private static double ToPoints(int millimeters) => millimeters / 25.4 * 72;

    /// <summary>paneに表示済みの文書をPDFにする。windowはpaneを置いたウインドウ。</summary>
    public static async Task CreateAsync(WebPane pane, nint window, PrintLayout layout, string path)
    {
        var raw = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.pdf");
        try
        {
            if (!await RunAsync(StartCreating(pane, layout, raw), window).WaitAsync(Limit) || CountPages(raw) == 0)
                throw new IOException("PDFを作成できませんでした。");
            if (layout.PageNumbers) AddNumbers(raw, path, ToPoints(layout.MarginMm[2]));
            else File.Move(raw, path, true);
        }
        finally
        {
            File.Delete(raw);
        }
    }

    /// <summary>PDFをmacOS標準の印刷画面で開く。プリンター、部数、ページの範囲はその画面で選ぶ。</summary>
    /// <returns>印刷した場合だけtrue。取り消した場合はfalse。</returns>
    public static Task<bool> PrintAsync(string path, nint window, PrintLayout layout, string title)
    {
        NativeLibrary.Load("/System/Library/Frameworks/PDFKit.framework/PDFKit");
        var document = SendMessage(SendMessage(GetClass("PDFDocument"), GetSelector("alloc")), GetSelector("initWithURL:"), CreateUrl(path));
        if (document == 0) throw new IOException("作成したPDFを読み込めません。");
        // PDFの余白を二重に付けないよう、用紙いっぱいに印刷する。
        var information = CreateInformation(layout, [0, 0, 0, 0]);
        var operation = CreateOperation(document, GetSelector("printOperationForPrintInfo:scalingMode:autoRotate:"), information, 0, false);
        SendMessage(operation, GetSelector("setJobTitle:"), CreateString(title));
        SendMessage(information, GetSelector("release"));
        SendMessage(document, GetSelector("release"));
        return RunAsync(operation, window);
    }

    private static nint StartCreating(WebPane pane, PrintLayout layout, string path)
    {
        var view = (pane.TryGetPlatformHandle() as IAppleWKWebViewPlatformHandle)?.WKWebView ?? throw new InvalidOperationException("印刷用の画面を準備できません。");
        SetFlag(SendMessage(SendMessage(view, GetSelector("configuration")), GetSelector("preferences")), GetSelector("setShouldPrintBackgrounds:"), true);
        var information = CreateInformation(layout, layout.MarginMm);
        SendMessage(information, GetSelector("setJobDisposition:"), GetConstant("AppKit", "NSPrintSaveJob"));
        SendPair(SendMessage(information, GetSelector("dictionary")), GetSelector("setObject:forKey:"), CreateUrl(path), GetConstant("AppKit", "NSPrintJobSavingURL"));
        var operation = SendMessage(view, GetSelector("printOperationWithPrintInfo:"), information);
        SendMessage(information, GetSelector("release"));
        SetFlag(operation, GetSelector("setShowsPrintPanel:"), false);
        SetFlag(operation, GetSelector("setShowsProgressPanel:"), false);
        var paper = GetPaper(layout);
        SetFrame(SendMessage(operation, GetSelector("view")), GetSelector("setFrame:"), new() { Width = paper.Width, Height = paper.Height });
        return operation;
    }

    // WebKitはページの準備を非同期に行うため、その場で待つrunOperationは使えない。
    private static async Task<bool> RunAsync(nint operation, nint window)
    {
        if (_running is not null) throw new InvalidOperationException("別の印刷の処理が終わっていません。");
        _running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (_listener == 0) _listener = CreateListener();
            RunModal(operation, GetSelector("runOperationModalForWindow:delegate:didRunSelector:contextInfo:"), window, _listener, GetSelector("printOperationDidRun:success:contextInfo:"), 0);
            return await _running.Task;
        }
        finally
        {
            _running = null;
        }
    }

    private static unsafe nint CreateListener()
    {
        var type = AllocateClass(GetClass("NSObject"), "KinokoPrintListener", 0);
        AddMethod(type, GetSelector("printOperationDidRun:success:contextInfo:"), (nint)(delegate* unmanaged<nint, nint, nint, byte, nint, void>)&OnFinished, "v@:@B^v");
        RegisterClass(type);
        return SendMessage(SendMessage(type, GetSelector("alloc")), GetSelector("init"));
    }

    [UnmanagedCallersOnly]
    private static void OnFinished(nint self, nint selector, nint operation, byte success, nint context) => _running?.TrySetResult(success != 0);

    private static nint CreateInformation(PrintLayout layout, IReadOnlyList<int> marginMm)
    {
        var information = SendMessage(SendMessage(GetClass("NSPrintInfo"), GetSelector("alloc")), GetSelector("init"));
        var paper = GetPaper(layout);
        SetSize(information, GetSelector("setPaperSize:"), new() { Width = paper.Width, Height = paper.Height });
        SendMessage(information, GetSelector("setOrientation:"), layout.Landscape ? 1 : 0);
        string[] sides = ["Top", "Right", "Bottom", "Left"];
        for (int i = 0; i < sides.Length; i++) SetNumber(information, GetSelector($"set{sides[i]}Margin:"), ToPoints(marginMm[i]));
        SetFlag(information, GetSelector("setHorizontallyCentered:"), false);
        SetFlag(information, GetSelector("setVerticallyCentered:"), false);
        return information;
    }

    /// <summary>PDFのページ数。読めない場合は0。</summary>
    public static int CountPages(string path)
    {
        if (!File.Exists(path)) return 0;
        var document = OpenPdf(CreateUrl(path));
        if (document == 0) return 0;
        int count = (int)GetPageCount(document);
        ReleasePdf(document);
        return count;
    }

    /// <summary>1ページを、指定した幅の画像にする。</summary>
    public static Bitmap DrawPage(string path, int number, int width)
    {
        var document = OpenPdf(CreateUrl(path));
        if (document == 0) throw new IOException("作成したPDFを読み込めません。");
        nint space = 0, context = 0;
        try
        {
            var page = GetPage(document, (nuint)number);
            var box = GetBox(page, 0);
            double scale = width / box.Width;
            var size = new PixelSize(width, (int)Math.Round(box.Height * scale));
            var bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using var buffer = bitmap.Lock();
            space = CreateColorSpace();
            context = CreateBitmap(buffer.Address, (nuint)size.Width, (nuint)size.Height, 8, (nuint)buffer.RowBytes, space, BgraFormat);
            if (context == 0) throw new IOException("ページを表示できません。");
            SetFill(context, 1, 1, 1, 1);
            FillRect(context, new() { Width = size.Width, Height = size.Height });
            Scale(context, scale, scale);
            DrawPdfPage(context, page);
            return bitmap;
        }
        finally
        {
            if (context != 0) ReleaseContext(context);
            if (space != 0) ReleaseColorSpace(space);
            ReleasePdf(document);
        }
    }

    // WebKitは書式で指定した余白のページ番号を出さないため、できたPDFに書き加える。
    private static void AddNumbers(string source, string target, double margin)
    {
        var document = OpenPdf(CreateUrl(source));
        var box = GetBox(GetPage(document, 1), 0);
        var context = CreatePdf(CreateUrl(target), ref box, 0);
        if (context == 0)
        {
            ReleasePdf(document);
            throw new IOException("PDFを保存できません。");
        }
        var font = GetFont(GetClass("NSFont"), GetSelector("systemFontOfSize:"), NumberSize);
        var style = SendPair(GetClass("NSDictionary"), GetSelector("dictionaryWithObject:forKey:"), font, GetConstant("AppKit", "NSFontAttributeName"));
        for (nuint number = 1; number <= GetPageCount(document); number++)
        {
            var page = GetPage(document, number);
            box = GetBox(page, 0);
            BeginPage(context, ref box);
            DrawPdfPage(context, page);
            var text = SendPair(SendMessage(GetClass("NSAttributedString"), GetSelector("alloc")), GetSelector("initWithString:attributes:"), CreateString(number.ToString()), style);
            var line = CreateLine(text);
            MoveText(context, (box.Width - MeasureLine(line, 0, 0, 0)) / 2, Math.Max(2, (margin - NumberSize) / 2));
            DrawLine(line, context);
            ReleaseObject(line);
            SendMessage(text, GetSelector("release"));
            EndPage(context);
        }
        ClosePdf(context);
        ReleaseContext(context);
        ReleasePdf(document);
    }

    private static nint CreateUrl(string path) => SendMessage(GetClass("NSURL"), GetSelector("fileURLWithPath:"), CreateString(path));

    private static nint GetConstant(string framework, string name) =>
        Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load($"/System/Library/Frameworks/{framework}.framework/{framework}"), name));

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public double Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public double X, Y, Width, Height;
    }

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint SendPair(nint target, nint selector, nint first, nint second);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint CreateOperation(nint target, nint selector, nint information, nint scaling, [MarshalAs(UnmanagedType.I1)] bool rotate);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint GetFont(nint target, nint selector, double size);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void SetFlag(nint target, nint selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void SetSize(nint target, nint selector, NativeSize value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void SetFrame(nint target, nint selector, NativeRect value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void RunModal(nint target, nint selector, nint window, nint listener, nint finished, nint context);

    [LibraryImport(Library, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint AllocateClass(nint parent, string name, nuint extra);

    [LibraryImport(Library, EntryPoint = "objc_registerClassPair")]
    private static partial void RegisterClass(nint type);

    [LibraryImport(Library, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte AddMethod(nint type, nint selector, nint implementation, string types);

    [LibraryImport(Graphics, EntryPoint = "CGPDFDocumentCreateWithURL")]
    private static partial nint OpenPdf(nint url);

    [LibraryImport(Graphics, EntryPoint = "CGPDFDocumentRelease")]
    private static partial void ReleasePdf(nint document);

    [LibraryImport(Graphics, EntryPoint = "CGPDFDocumentGetNumberOfPages")]
    private static partial nuint GetPageCount(nint document);

    [LibraryImport(Graphics, EntryPoint = "CGPDFDocumentGetPage")]
    private static partial nint GetPage(nint document, nuint number);

    [LibraryImport(Graphics, EntryPoint = "CGPDFPageGetBoxRect")]
    private static partial NativeRect GetBox(nint page, int box);

    [LibraryImport(Graphics, EntryPoint = "CGPDFContextCreateWithURL")]
    private static partial nint CreatePdf(nint url, ref NativeRect box, nint information);

    [LibraryImport(Graphics, EntryPoint = "CGPDFContextClose")]
    private static partial void ClosePdf(nint context);

    [LibraryImport(Graphics, EntryPoint = "CGContextBeginPage")]
    private static partial void BeginPage(nint context, ref NativeRect box);

    [LibraryImport(Graphics, EntryPoint = "CGContextEndPage")]
    private static partial void EndPage(nint context);

    [LibraryImport(Graphics, EntryPoint = "CGContextDrawPDFPage")]
    private static partial void DrawPdfPage(nint context, nint page);

    [LibraryImport(Graphics, EntryPoint = "CGContextRelease")]
    private static partial void ReleaseContext(nint context);

    [LibraryImport(Graphics, EntryPoint = "CGColorSpaceCreateDeviceRGB")]
    private static partial nint CreateColorSpace();

    [LibraryImport(Graphics, EntryPoint = "CGColorSpaceRelease")]
    private static partial void ReleaseColorSpace(nint space);

    [LibraryImport(Graphics, EntryPoint = "CGBitmapContextCreate")]
    private static partial nint CreateBitmap(nint data, nuint width, nuint height, nuint bits, nuint rowBytes, nint space, uint format);

    [LibraryImport(Graphics, EntryPoint = "CGContextSetRGBFillColor")]
    private static partial void SetFill(nint context, double red, double green, double blue, double alpha);

    [LibraryImport(Graphics, EntryPoint = "CGContextFillRect")]
    private static partial void FillRect(nint context, NativeRect rect);

    [LibraryImport(Graphics, EntryPoint = "CGContextScaleCTM")]
    private static partial void Scale(nint context, double x, double y);

    [LibraryImport(Graphics, EntryPoint = "CGContextSetTextPosition")]
    private static partial void MoveText(nint context, double x, double y);

    [LibraryImport(Text, EntryPoint = "CTLineCreateWithAttributedString")]
    private static partial nint CreateLine(nint text);

    [LibraryImport(Text, EntryPoint = "CTLineDraw")]
    private static partial void DrawLine(nint line, nint context);

    [LibraryImport(Text, EntryPoint = "CTLineGetTypographicBounds")]
    private static partial double MeasureLine(nint line, nint ascent, nint descent, nint leading);

    [LibraryImport(Foundation, EntryPoint = "CFRelease")]
    private static partial void ReleaseObject(nint value);
}
