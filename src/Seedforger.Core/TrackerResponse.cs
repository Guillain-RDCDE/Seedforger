using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using Seedforger.BitTorrent;

namespace Seedforger {
  internal class TrackerResponse {
    /// <summary>Largest answer accepted, on the wire as well as once decompressed.</summary>
    internal const int MaxBytes = 4 * 1024 * 1024;

    private const int MaxHeaderBytes = 64 * 1024;

    // Room for tens of thousands of peers in the long form (one dictionary each).
    private const int MaxValues = 250_000;

    private bool chunkedEncoding;

    internal bool doRedirect;

    internal string RedirectionURL;

    internal bool response_status_302;

    internal TrackerResponse(MemoryStream responseStream) {
      string text2;
      var raw = responseStream.ToArray();
      var position = 0;
      Headers = string.Empty;
      Body = string.Empty;
      ContentEncoding = string.Empty;
      Charset = string.Empty;
      RedirectionURL = string.Empty;
      do {
        // A response that ends inside its headers is malformed.
        text2 = ReadLine(raw, ref position) ?? throw new InvalidDataException("The tracker response ended inside its headers.");
        if (position > MaxHeaderBytes) throw new InvalidDataException("The tracker response has oversized headers.");
        var num1 = text2.IndexOf("302 Found");
        if (num1 >= 0) {
          response_status_302 = true;
        }
        else {
          num1 = text2.IndexOf("Location: ");
          if (num1 >= 0) {
            RedirectionURL = text2.Substring(num1 + 10);
          }
          else {
            num1 = text2.IndexOf("Content-Encoding: ", StringComparison.OrdinalIgnoreCase);
            if (num1 >= 0) {
              ContentEncoding = text2.Substring(num1 + 0x12).ToLower();
            }
            else {
              num1 = text2.IndexOf("charset=");
              if (num1 >= 0) {
                Charset = text2.Substring(num1 + 8).ToLower();
              }
              else {
                num1 = text2.IndexOf("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase);
                if (num1 >= 0) {
                  chunkedEncoding = true;
                }
              }
            }
          }
        }
      } while (text2.Length != 0);

      Headers = Encodings.Decode(raw.AsSpan(0, position));
      if (response_status_302 && RedirectionURL != string.Empty) {
        doRedirect = true;
        return;
      }

      var body = chunkedEncoding ? Dechunk(raw, position) : raw[position..];
      try {
        // Decompress only what carries the gzip signature, whatever the header claims.
        if ((ContentEncoding == "gzip" || ContentEncoding == "x-gzip") && body.AsSpan().StartsWith(GzipSignature)) {
          using var gzip = new GZipStream(new MemoryStream(body), CompressionMode.Decompress);
          body = BoundedRead.ToEnd(gzip, MaxBytes);
        }
        Dict = BEncode.Parse(body, MaxValues) as ValueDictionary ?? throw new TorrentException("The answer is not a bencoded dictionary.");
      }
      catch (Exception ex) when (ex is TorrentException or InvalidDataException or IOException) {
        Error = ex.Message;
      }
      Body = Encodings.Decode(body);
    }

    private static ReadOnlySpan<byte> GzipSignature => [0x1F, 0x8B];

    /// <summary>Why <see cref="Dict"/> is null, when the body could not be decoded.</summary>
    internal string? Error { get; private set; }

    internal string Body { get; private set; }

    internal string Charset { get; private set; }

    internal string ContentEncoding { get; private set; }

    /// <summary>The decoded bencoded body; null on a redirect or an undecodable body.</summary>
    internal ValueDictionary? Dict { get; private set; }

    internal string Headers { get; private set; }

    /// <summary>The line at <paramref name="position"/> without its line break, or null
    /// when the data ends before one.</summary>
    private static string? ReadLine(byte[] raw, ref int position) {
      var rest = raw.AsSpan(position);
      var length = rest.IndexOf((byte) '\n');
      if (length < 0) return null;
      position += length + 1;
      var line = rest[..length];
      if (line.EndsWith("\r"u8)) line = line[..^1];
      return Encodings.Decode(line);
    }

    /// <summary>Joins the chunks. A chunk cut short gives what it holds, whatever size it
    /// announced: the bencode reader then tells whether the answer is complete.</summary>
    private static byte[] Dechunk(byte[] raw, int position) {
      using var body = new MemoryStream();
      while (ReadLine(raw, ref position) is { } header
             && int.TryParse(header.Split(' ', ';')[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) && size > 0) {
        size = Math.Min(size, raw.Length - position);
        body.Write(raw, position, size);
        position += size;
        if (ReadLine(raw, ref position) == null) break; // the line break that ends the chunk
      }
      return body.ToArray();
    }
  }
}
