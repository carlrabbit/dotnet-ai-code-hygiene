using System.Text;

namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>The decoded text of one source with its exact encoding and byte-order mark, so an encode returns the original bytes.</summary>
internal sealed record RazorText(string Text, Encoding Encoding, byte[] Preamble)
{
    /// <summary>The bytes of this text in the original encoding, with the original byte-order mark.</summary>
    public byte[] Encode(string text)
    {
        byte[] body = Encoding.GetBytes(text);
        if (Preamble.Length == 0) { return body; }
        var result = new byte[Preamble.Length + body.Length];
        Preamble.CopyTo(result, 0);
        body.CopyTo(result, Preamble.Length);
        return result;
    }
}

/// <summary>
/// Strict, lossless decoding of Razor sources: UTF-8 with or without a byte-order mark, and BOM-marked UTF-16 little- or big-endian. A source is
/// decoded only when re-encoding the decoded text reproduces the original bytes exactly; every other source is unsupported and is skipped.
/// </summary>
internal static class RazorEncoding
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] Utf16LeBom = [0xFF, 0xFE];
    private static readonly byte[] Utf16BeBom = [0xFE, 0xFF];

    /// <summary>Decodes one source; on failure, returns the reason and no text.</summary>
    internal static bool TryDecode(byte[] bytes, out RazorText? decoded, out string reason)
    {
        decoded = null;
        reason = string.Empty;
        try
        {
            Encoding encoding;
            byte[] preamble;
            int offset;
            if (StartsWith(bytes, Utf8Bom))
            {
                encoding = new UTF8Encoding(false, throwOnInvalidBytes: true);
                preamble = Utf8Bom;
                offset = Utf8Bom.Length;
            }
            else if (StartsWith(bytes, Utf16LeBom))
            {
                encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
                preamble = Utf16LeBom;
                offset = Utf16LeBom.Length;
            }
            else if (StartsWith(bytes, Utf16BeBom))
            {
                encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
                preamble = Utf16BeBom;
                offset = Utf16BeBom.Length;
            }
            else
            {
                encoding = new UTF8Encoding(false, throwOnInvalidBytes: true);
                preamble = [];
                offset = 0;
            }

            string text = encoding.GetString(bytes, offset, bytes.Length - offset);
            var candidate = new RazorText(text, encoding, preamble);
            // Round trip before any edit is permitted: lossless decoding is proven, not assumed.
            if (!candidate.Encode(text).AsSpan().SequenceEqual(bytes))
            {
                reason = "the encoding does not round-trip the original bytes";
                return false;
            }

            decoded = candidate;
            return true;
        }
        catch (DecoderFallbackException)
        {
            reason = "invalid or unsupported encoding";
            return false;
        }
        catch (EncoderFallbackException)
        {
            reason = "invalid or unsupported encoding";
            return false;
        }
    }

    private static bool StartsWith(byte[] bytes, byte[] prefix) => bytes.Length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);
}
