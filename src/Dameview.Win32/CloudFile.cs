using Windows.Win32.Storage.FileSystem;

namespace Dameview.Win32;

internal static class CloudFile
{
    /// <summary>Whether the file's contents are only in the cloud, so that reading it downloads it.</summary>
    /// <remarks>
    /// Windows can hide <see cref="FileAttributes.Offline"/> on such files from an app, but not this attribute.
    /// </remarks>
    internal static bool IsOnlineOnly(string path) =>
        ((uint)File.GetAttributes(path) & (uint)FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS) != 0;
}
