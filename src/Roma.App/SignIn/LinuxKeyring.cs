using System.Runtime.InteropServices;

namespace Roma.App.SignIn;

/// <summary>Asks libsecret what the storage library does not tell: whether a sign-in is there but locked.</summary>
internal static class LinuxKeyring
{
    private const string Secret = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const int SearchAll = 1 << 1;

    // What the sign-in is saved under.
    public static readonly KeyValuePair<string, string> Application = new("Application", "com.roma.desktop");
    public static readonly KeyValuePair<string, string> Kind = new("Kind", "sign-in");

    /// <summary>Never asks the person to unlock anything.</summary>
    public static bool HasLockedSignIn()
    {
        var glib = NativeLibrary.Load(GLib);
        var attributes = g_hash_table_new(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        nint[] texts = [.. new[] { Application.Key, Application.Value, Kind.Key, Kind.Value }.Select(Marshal.StringToCoTaskMemUTF8)];
        try
        {
            g_hash_table_insert(attributes, texts[0], texts[1]);
            g_hash_table_insert(attributes, texts[2], texts[3]);
            var items = secret_service_search_sync(0, 0, attributes, SearchAll, 0, out var error);
            if (error != 0)
            {
                g_error_free(error);
                throw new TokenStoreException();
            }

            var isLocked = false;
            for (var node = items; node != 0; node = Marshal.ReadIntPtr(node, nint.Size))
            {
                // A GList node starts with its data, then the next node.
                var item = Marshal.ReadIntPtr(node);
                isLocked |= secret_item_get_locked(item) != 0;
                g_object_unref(item);
            }

            g_list_free(items);
            return isLocked;
        }
        finally
        {
            g_hash_table_unref(attributes);
            Array.ForEach(texts, Marshal.FreeCoTaskMem);
        }
    }

    [DllImport(Secret)]
    private static extern nint secret_service_search_sync(nint service, nint schema, nint attributes, int flags, nint cancellable, out nint error);

    [DllImport(Secret)]
    private static extern int secret_item_get_locked(nint item);

    [DllImport(GLib)]
    private static extern nint g_hash_table_new(nint hash, nint equal);

    [DllImport(GLib)]
    private static extern int g_hash_table_insert(nint table, nint key, nint value);

    [DllImport(GLib)]
    private static extern void g_hash_table_unref(nint table);

    [DllImport(GLib)]
    private static extern void g_list_free(nint list);

    [DllImport(GLib)]
    private static extern void g_error_free(nint error);

    [DllImport(GObject)]
    private static extern void g_object_unref(nint item);
}
