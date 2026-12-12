using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace JobTracker.Services;

internal static class DocumentFormat
{
    private const int PackageMetadataLimit = 256 * 1024;
    private const int DocumentXmlLimit = 5 * 1024 * 1024;
    private const string OfficeDocumentRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string StrictOfficeDocumentRelationship = "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";
    private const string WordDocumentContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly Uri PackageRoot = new("https://document.invalid/");
    private static ReadOnlySpan<byte> PdfWhitespace => "\0\t\n\f\r "u8;

    internal static bool Matches(string extension, byte[] content) => extension switch
    {
        ".pdf" => IsPdf(content),
        ".docx" => IsDocx(content),
        _ => false
    };

    private static bool IsPdf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 9 || !bytes.StartsWith("%PDF-"u8) || bytes[6] != (byte)'.' ||
            !((bytes[5] == (byte)'1' && bytes[7] is >= (byte)'0' and <= (byte)'7') ||
              (bytes[5] == (byte)'2' && bytes[7] == (byte)'0')) || !PdfWhitespace.Contains(bytes[8]))
        {
            return false;
        }

        var file = bytes.TrimEnd(PdfWhitespace);
        if (!file.EndsWith("%%EOF"u8))
        {
            return false;
        }

        var beforeEof = file[..^5];
        var startXref = beforeEof.LastIndexOf("startxref"u8);
        if (startXref <= 8 || startXref + 9 == beforeEof.Length ||
            !PdfWhitespace.Contains(beforeEof[startXref - 1]) || !PdfWhitespace.Contains(beforeEof[startXref + 9]) ||
            !PdfWhitespace.Contains(beforeEof[^1]) ||
            !int.TryParse(beforeEof[(startXref + 9)..].Trim(PdfWhitespace), NumberStyles.None,
                CultureInfo.InvariantCulture, out var offset) || offset < 9 || offset >= startXref)
        {
            return false;
        }

        var xref = file[offset..startXref];
        if (xref.StartsWith("xref"u8) && xref.Length > 4 && PdfWhitespace.Contains(xref[4]))
        {
            return xref.IndexOf("trailer"u8) >= 0;
        }

        // PDF 1.5+ can point to an indirect cross-reference stream instead of a table.
        if (!ConsumeDecimalToken(ref xref) || !ConsumeDecimalToken(ref xref) || !xref.StartsWith("obj"u8))
        {
            return false;
        }

        var dictionary = xref[3..].TrimStart(PdfWhitespace);
        var stream = dictionary.IndexOf("stream"u8);
        if (!dictionary.StartsWith("<<"u8) || stream < 0)
        {
            return false;
        }

        var type = dictionary[..stream].IndexOf("/Type"u8);
        var name = type < 0 ? ReadOnlySpan<byte>.Empty : dictionary[(type + 5)..stream].TrimStart(PdfWhitespace);
        return name.StartsWith("/XRef"u8) && name.Length > 5 &&
            (PdfWhitespace.Contains(name[5]) || name[5] is (byte)'/' or (byte)'>');
    }

    private static bool ConsumeDecimalToken(ref ReadOnlySpan<byte> value)
    {
        var end = value.IndexOfAny(PdfWhitespace);
        if (end <= 0 || !int.TryParse(value[..end], NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        value = value[end..].TrimStart(PdfWhitespace);
        return true;
    }

    private static bool IsDocx(byte[] content)
    {
        if (!content.AsSpan().StartsWith("PK\u0003\u0004"u8))
        {
            return false;
        }

        try
        {
            using var package = new MemoryStream(content, writable: false);
            using var archive = new ZipArchive(package, ZipArchiveMode.Read);
            var relationships = ReadPackageMetadata(archive.GetEntry("_rels/.rels"));
            var target = relationships?.Name == Relationships + "Relationships"
                ? (string?)relationships.Elements(Relationships + "Relationship").FirstOrDefault(relationship =>
                    ((string?)relationship.Attribute("Type") is OfficeDocumentRelationship or StrictOfficeDocumentRelationship) &&
                    ((string?)relationship.Attribute("TargetMode") is null or "Internal"))?.Attribute("Target")
                : null;

            if (string.IsNullOrEmpty(target) || !Uri.TryCreate(PackageRoot, target, out var part) ||
                part.Host != PackageRoot.Host || part.Scheme != PackageRoot.Scheme || part.Port != PackageRoot.Port ||
                part.UserInfo.Length > 0 ||
                part.Query.Length > 0 || part.Fragment.Length > 0)
            {
                return false;
            }

            var types = ReadPackageMetadata(archive.GetEntry("[Content_Types].xml"));
            var entry = archive.GetEntry(Uri.UnescapeDataString(part.AbsolutePath.TrimStart('/')));
            if (types?.Name != ContentTypes + "Types" || entry is null || entry.Length > DocumentXmlLimit)
            {
                return false;
            }

            var contentType = (string?)types.Elements(ContentTypes + "Override").FirstOrDefault(item =>
                (string?)item.Attribute("PartName") == part.AbsolutePath)?.Attribute("ContentType")
                ?? (string?)types.Elements(ContentTypes + "Default").FirstOrDefault(item =>
                    string.Equals((string?)item.Attribute("Extension"), Path.GetExtension(entry.FullName).TrimStart('.'),
                        StringComparison.OrdinalIgnoreCase))?.Attribute("ContentType");
            if (contentType != WordDocumentContentType)
            {
                return false;
            }

            using var documentStream = entry.Open();
            using var reader = XmlReader.Create(documentStream, XmlSettings(DocumentXmlLimit));
            reader.MoveToContent();
            var wordNamespace = reader.NamespaceURI;
            if (reader.LocalName != "document" ||
                wordNamespace is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main" or "http://purl.oclc.org/ooxml/wordprocessingml/main") ||
                !reader.ReadToDescendant("body", wordNamespace))
            {
                return false;
            }

            while (reader.Read())
            {
                // Read through the end to reject truncated XML without building a document tree.
            }

            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or XmlException)
        {
            return false;
        }
    }

    private static XElement? ReadPackageMetadata(ZipArchiveEntry? entry)
    {
        if (entry is null || entry.Length > PackageMetadataLimit)
        {
            return null;
        }

        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, XmlSettings(PackageMetadataLimit));
        return XDocument.Load(reader).Root;
    }

    private static XmlReaderSettings XmlSettings(long limit) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = limit
    };
}
