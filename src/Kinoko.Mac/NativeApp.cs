using System.Runtime.InteropServices;

namespace Kinoko.Mac;

/// <summary>Avaloniaにない、macOSの操作を呼び出す。</summary>
internal static unsafe partial class NativeApp
{
    private const string Library = "/usr/lib/libobjc.dylib";
    private const string CoreVideo = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const nuint CopyOperation = 1;

    // Web画面が元から持つ、ショートカットの処理。
    private static delegate* unmanaged<nint, nint, nint, byte> _handleShortcut;

    // Web画面が元から持つ、クリックの処理と、Web画面ごとの押した回数。
    private static delegate* unmanaged<nint, nint, nint, void> _handleClick;
    private static readonly Dictionary<nint, int> _clicks = [];

    // Web画面が元から持つ、ドラッグの処理。セレクターで引く。
    private static readonly Dictionary<nint, nint> _handleDrag = [];

    /// <summary>Web画面の上にファイルを落としたときに、そのパスを知らせる。</summary>
    public static event Action<IReadOnlyList<string>>? FilesDropped;

    /// <summary>メニューバーの見出しが、選ばれて光っているかどうか。</summary>
    public static bool IsMenuHighlighted => GetMainMenu() is var menu and not 0 && SendMessage(menu, GetSelector("highlightedItem")) != 0;

    public static void Hide() => Send("hide:");
    public static void HideOthers() => Send("hideOtherApplications:");
    public static void ShowAll() => Send("unhideAllApplications:");

    /// <summary>Web画面の表示の倍率を変える。</summary>
    public static void SetPageZoom(nint webView, double zoom) => SetNumber(webView, GetSelector("setPageZoom:"), zoom);

    /// <summary>キー入力の受け取り先を、Web画面からAvaloniaの部品に戻す。</summary>
    public static void TakeKeyInput(nint window, nint view) => SendMessage(window, GetSelector("makeFirstResponder:"), view);

    /// <summary>WebKitに取り消しの履歴を記録させない。文書の履歴と二重になり、Command+Zで本文と原文が食い違うため。</summary>
    public static void DisableNativeUndo(nint webView)
    {
        var manager = SendMessage(webView, GetSelector("undoManager"));
        // 無効にした回数が数えられるため、有効な場合だけ呼ぶ。
        if (manager != 0 && IsTrue(manager, GetSelector("isUndoRegistrationEnabled")))
            SendMessage(manager, GetSelector("disableUndoRegistration"));
    }

    /// <summary>
    /// メニューのショートカットを、Web画面より先にメニューへ渡す。
    /// Web画面にカーソルがあると、Command+Qなどがメニューまで届かないため。
    /// </summary>
    public static void PreferMenuShortcuts(nint webView)
    {
        if (_handleShortcut != null) return;
        var type = GetObjectClass(webView);
        var selector = GetSelector("performKeyEquivalent:");
        _handleShortcut = (delegate* unmanaged<nint, nint, nint, byte>)GetImplementation(type, selector);
        ReplaceMethod(type, selector, (nint)(delegate* unmanaged<nint, nint, nint, byte>)&HandleShortcut, "B@:@");
    }

    [UnmanagedCallersOnly]
    private static byte HandleShortcut(nint webView, nint selector, nint keyEvent)
    {
        var menu = GetMainMenu();
        return menu != 0 && IsTrue(menu, selector, keyEvent) ? (byte)1 : _handleShortcut(webView, selector, keyEvent);
    }

    /// <summary>Web画面を押した回数を数える。押した知らせは、本文の処理が遅れると、後から出した命令よりも遅く届くため。</summary>
    public static void CountClicks(nint webView)
    {
        if (_handleClick != null) return;
        var type = GetObjectClass(webView);
        var selector = GetSelector("mouseDown:");
        _handleClick = (delegate* unmanaged<nint, nint, nint, void>)GetImplementation(type, selector);
        ReplaceMethod(type, selector, (nint)(delegate* unmanaged<nint, nint, nint, void>)&HandleClick, "v@:@");
    }

    public static int GetClickCount(nint webView) => _clicks.GetValueOrDefault(webView);

    [UnmanagedCallersOnly]
    private static void HandleClick(nint webView, nint selector, nint mouseEvent)
    {
        _clicks[webView] = GetClickCount(webView) + 1;
        _handleClick(webView, selector, mouseEvent);
    }

    /// <summary>
    /// 点灯している画面が現れるまで待つ。Avaloniaは、画面がすべて消えている間に起動すると、表示の更新を準備できずに異常終了するため。
    /// </summary>
    public static void WaitForDisplay()
    {
        var mode = CreateText(0, "kCFRunLoopDefaultMode", Utf8Encoding);
        try
        {
            nint link;
            // 画面の状態の変化を受け取れるよう、待つ間もmacOSの通知を処理する。
            while (CreateDisplayLink(out link) != 0)
                if (RunLoop(mode, 0.5, false) == RunLoopFinished) Thread.Sleep(500);
            ReleaseDisplayLink(link);
        }
        finally
        {
            ReleaseText(mode);
        }
    }

    /// <summary>
    /// Web画面の上に落としたファイルを、アプリで開けるようにする。文字などのドラッグは、元の処理に任せる。
    /// Web画面がドラッグを先に受け取り、Avaloniaまで届かないため。
    /// </summary>
    public static void ReceiveFileDrops(nint webView)
    {
        if (_handleDrag.Count > 0) return;
        var type = GetObjectClass(webView);
        void Replace(string name, nint implementation, string types)
        {
            var selector = GetSelector(name);
            _handleDrag[selector] = GetImplementation(type, selector);
            ReplaceMethod(type, selector, implementation, types);
        }
        var move = (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&HandleDragMove;
        var drop = (nint)(delegate* unmanaged<nint, nint, nint, byte>)&HandleDrop;
        Replace("draggingEntered:", move, "Q@:@");
        Replace("draggingUpdated:", move, "Q@:@");
        Replace("prepareForDragOperation:", drop, "B@:@");
        Replace("performDragOperation:", drop, "B@:@");
        Replace("concludeDragOperation:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&HandleDragEnd, "v@:@");
    }

    [UnmanagedCallersOnly]
    private static nuint HandleDragMove(nint webView, nint selector, nint drag) => HasFiles(drag)
        ? CopyOperation : ((delegate* unmanaged<nint, nint, nint, nuint>)_handleDrag[selector])(webView, selector, drag);

    [UnmanagedCallersOnly]
    private static byte HandleDrop(nint webView, nint selector, nint drag)
    {
        if (!HasFiles(drag)) return ((delegate* unmanaged<nint, nint, nint, byte>)_handleDrag[selector])(webView, selector, drag);
        if (selector == GetSelector("performDragOperation:")) FilesDropped?.Invoke(GetFiles(drag));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void HandleDragEnd(nint webView, nint selector, nint drag)
    {
        if (!HasFiles(drag)) ((delegate* unmanaged<nint, nint, nint, void>)_handleDrag[selector])(webView, selector, drag);
    }

    private static bool HasFiles(nint drag) =>
        IsTrue(SendMessage(GetPasteboard(drag), GetSelector("types")), GetSelector("containsObject:"), CreateString("public.file-url"));

    private static List<string> GetFiles(nint drag)
    {
        var items = SendMessage(GetPasteboard(drag), GetSelector("pasteboardItems"));
        int count = (int)SendMessage(items, GetSelector("count"));
        var files = new List<string>();
        for (int i = 0; i < count; i++)
        {
            var address = SendMessage(SendMessage(items, GetSelector("objectAtIndex:"), i), GetSelector("stringForType:"), CreateString("public.file-url"));
            if (address == 0) continue;
            // Finderは、場所の代わりに番号で表したURLを渡すことがある。
            var url = SendMessage(SendMessage(GetClass("NSURL"), GetSelector("URLWithString:"), address), GetSelector("filePathURL"));
            var path = SendMessage(SendMessage(url, GetSelector("path")), GetSelector("UTF8String"));
            if (Marshal.PtrToStringUTF8(path) is { } file) files.Add(file);
        }
        return files;
    }

    private static nint GetPasteboard(nint drag) => SendMessage(drag, GetSelector("draggingPasteboard"));

    private static nint GetMainMenu() =>
        SendMessage(SendMessage(GetClass("NSApplication"), GetSelector("sharedApplication")), GetSelector("mainMenu"));

    internal static nint CreateString(string value) => SendMessage(GetClass("NSString"), GetSelector("stringWithUTF8String:"), value);

    private static void Send(string action) =>
        SendMessage(SendMessage(GetClass("NSApplication"), GetSelector("sharedApplication")), GetSelector(action), 0);

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetClass(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetSelector(string name);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendMessage(nint target, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool IsTrue(nint target, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool IsTrue(nint target, nint selector, nint argument);

    [LibraryImport(Library, EntryPoint = "object_getClass")]
    private static partial nint GetObjectClass(nint target);

    [LibraryImport(Library, EntryPoint = "class_getMethodImplementation")]
    private static partial nint GetImplementation(nint type, nint selector);

    [LibraryImport(Library, EntryPoint = "class_replaceMethod", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ReplaceMethod(nint type, nint selector, nint implementation, string types);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial nint SendMessage(nint target, nint selector, nint sender);

    [LibraryImport(Library, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint SendMessage(nint target, nint selector, string text);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    internal static partial void SetNumber(nint target, nint selector, double value);

    [LibraryImport(CoreVideo, EntryPoint = "CVDisplayLinkCreateWithActiveCGDisplays")]
    private static partial int CreateDisplayLink(out nint link);

    [LibraryImport(CoreVideo, EntryPoint = "CVDisplayLinkRelease")]
    private static partial void ReleaseDisplayLink(nint link);

    private const uint Utf8Encoding = 0x08000100;
    private const int RunLoopFinished = 1;

    [LibraryImport(CoreFoundation, EntryPoint = "CFStringCreateWithCString", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint CreateText(nint allocator, string text, uint encoding);

    [LibraryImport(CoreFoundation, EntryPoint = "CFRelease")]
    private static partial void ReleaseText(nint text);

    [LibraryImport(CoreFoundation, EntryPoint = "CFRunLoopRunInMode")]
    private static partial int RunLoop(nint mode, double seconds, [MarshalAs(UnmanagedType.I1)] bool returnAfterSourceHandled);
}
