using System;
using System.Diagnostics;
using System.IO;

namespace Seedforger {

  /// <summary>Reads streams whose length and pace somebody else decides.</summary>
  internal static class BoundedRead {

    /// <summary>Everything up to the end of <paramref name="stream"/>. Throws
    /// <see cref="InvalidDataException"/> past <paramref name="maxBytes"/>, or when data
    /// still trickles in after <paramref name="maxTime"/> (a socket's own timeout only
    /// covers the silence between two reads).</summary>
    internal static byte[] ToEnd(Stream stream, int maxBytes, TimeSpan? maxTime = null) {
      var clock = Stopwatch.StartNew();
      var buffer = new byte[32 * 1024];
      using var ms = new MemoryStream();
      int n;
      while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) {
        if (n > maxBytes - ms.Length) throw new InvalidDataException($"The data is larger than the {maxBytes / 1024} KiB accepted.");
        if (clock.Elapsed > maxTime) throw new InvalidDataException($"The data was still arriving after {maxTime.Value.TotalSeconds:0} s.");
        ms.Write(buffer, 0, n);
      }
      return ms.ToArray();
    }
  }
}
