using System.Runtime.InteropServices;

namespace Kinoko.Mac;

/// <summary>Avaloniaにない、macOSの操作を呼び出す。</summary>
internal static unsafe partial class NativeApp
{
    private const string Library = "/usr/lib/libobjc.dylib";

    // Web画面が元から持つ、ショートカットの処理。
    private static delegate* unmanaged<nint, nint, nint, byte> _handleShortcut;

    public static void Hide() => Send("hide:");
    public static void HideOthers() => Send("hideOtherApplications:");
    public static void ShowAll() => Send("unhideAllApplications:");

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
        var menu = SendMessage(SendMessage(GetClass("NSApplication"), GetSelector("sharedApplication")), GetSelector("mainMenu"));
        return menu != 0 && IsTrue(menu, selector, keyEvent) ? (byte)1 : _handleShortcut(webView, selector, keyEvent);
    }

    private static void Send(string action) =>
        SendMessage(SendMessage(GetClass("NSApplication"), GetSelector("sharedApplication")), GetSelector(action), 0);

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetSelector(string name);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint SendMessage(nint target, nint selector);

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
    private static partial nint SendMessage(nint target, nint selector, nint sender);
}
