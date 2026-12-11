using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

/// <summary>Reads a file's properties through the Windows property system, as Explorer shows them.</summary>
internal readonly unsafe ref struct ShellProperties
{
    private readonly IPropertyStore* _store;

    private ShellProperties(IPropertyStore* store) => _store = store;

    /// <remarks>Runs on a COM-initialized thread.</remarks>
    internal static T Read<T>(string path, Func<ShellProperties, T> read)
    {
        Guid iid = IPropertyStore.IID_Guid;
        void* instance;
        fixed (char* pathChars = path)
        {
            SHGetPropertyStoreFromParsingName(
                pathChars, null, GETPROPERTYSTOREFLAGS.GPS_BESTEFFORT, &iid, &instance).ThrowOnFailure();
        }

        var store = (IPropertyStore*)instance;
        try
        {
            return read(new ShellProperties(store));
        }
        finally
        {
            store->Release();
        }
    }

    /// <param name="name">A canonical property name such as <c>System.Photo.FNumber</c>.</param>
    /// <returns>The display text, or <see langword="null"/> if the value is missing, empty or cannot be formatted.</returns>
    internal string? Get(string name)
    {
        PSGetPropertyKeyFromName(name, out PROPERTYKEY key).ThrowOnFailure();
        PROPVARIANT value = default;
        _store->GetValue(&key, &value);
        try
        {
            if (value.vt == VARENUM.VT_EMPTY
                || PSFormatForDisplayAlloc(key, value, PROPDESC_FORMAT_FLAGS.PDFF_DEFAULT, out PWSTR display).Failed)
            {
                return null;
            }

            try
            {
                string text = display.ToString();
                return text.Length == 0 ? null : text;
            }
            finally
            {
                Marshal.FreeCoTaskMem((nint)display.Value);
            }
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }
}
