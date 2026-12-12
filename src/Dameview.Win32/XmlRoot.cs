using Windows.Win32.Data.Xml.XmlLite;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

internal readonly unsafe ref struct XmlRoot
{
    private readonly IXmlReader* _reader;

    private XmlRoot(IXmlReader* reader) => _reader = reader;

    internal static T Read<T>(ReadOnlySpan<byte> data, Func<XmlRoot, T> read, CancellationToken token)
    {
        CreateXmlReader(IXmlReader.IID_Guid, out void* instance, null).ThrowOnFailure();
        var reader = (IXmlReader*)instance;
        try
        {
            // Allow document type declarations without fetching external resources.
            reader->SetProperty((uint)XmlReaderProperty.XmlReaderProperty_XmlResolver, 0);
            reader->SetProperty((uint)XmlReaderProperty.XmlReaderProperty_DtdProcessing, (nint)DtdProcessing.DtdProcessing_Parse);
            IStream* stream = SHCreateMemStream(data);
            if (stream is null)
            {
                throw new IOException("Could not create XML stream.");
            }

            try
            {
                reader->SetInput((IUnknown*)stream);
            }
            finally
            {
                stream->Release();
            }

            XmlNodeType node;
            bool found = false;
            T result = default!;
            HRESULT status;
            while ((status = reader->Read(&node)) == 0)
            {
                token.ThrowIfCancellationRequested();
                if (!found && node == XmlNodeType.XmlNodeType_Element)
                {
                    result = read(new XmlRoot(reader));
                    found = true;
                }
            }

            return found && !status.Failed ? result : throw new InvalidDataException("Invalid XML document.");
        }
        finally
        {
            reader->Release();
        }
    }

    internal bool Is(string localName, string namespaceUri)
    {
        PCWSTR name;
        PCWSTR uri;
        _reader->GetLocalName(&name, null);
        _reader->GetNamespaceUri(&uri, null);
        return name.ToString() == localName && (string.IsNullOrEmpty(uri.ToString()) || uri.ToString() == namespaceUri);
    }

    internal string? GetAttribute(string name)
    {
        fixed (char* key = name)
        {
            if (_reader->MoveToAttributeByName(key, default) != 0)
            {
                return null;
            }
        }

        PCWSTR value;
        _reader->GetValue(&value, null);
        string? text = value.ToString();
        _reader->MoveToElement();
        return text;
    }
}
