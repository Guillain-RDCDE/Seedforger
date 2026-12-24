using System;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Seedforger.BitTorrent {
  internal class Torrent {
    // if the torrent is multiple files, an array of them

    // The longest path Windows can hold; the other systems stop well before.
    internal const int MaxPathChars = 32767;

    private string localTorrentFile = string.Empty; // path of the local torrent file

    private Int64 pieceLength; // length of each piece in bytes

    private Piece[]? pieceArray; // an array of the torrent pieces (null for a virtual torrent)

    private byte[]? infohash; // SHA-1 of the "info" bytes exactly as they stand in the file

    private int pieces; // number of pieces the file is made up of

    internal Collection<TorrentFile> PhysicalFiles { get; private set; }

    internal Torrent() {
      Data = new ValueDictionary();
      localTorrentFile = String.Empty;
      PhysicalFiles = new Collection<TorrentFile>();
    }

    internal Torrent(string localFilename) {
      PhysicalFiles = new Collection<TorrentFile>();
      if (!OpenTorrent(localFilename))
        throw new IOException("Could not read the torrent file: " + localFilename);
    }

    /// <summary>A "virtual" torrent from a magnet link: the hash and name come from
    /// the link, the size from the user (magnets carry neither size nor pieces).
    /// Enough to announce; not enough to serve real pieces.</summary>
    internal static Torrent FromMagnet(MagnetInfo magnet, ulong sizeBytes) {
      if (magnet == null) throw new ArgumentNullException(nameof(magnet));
      var t = new Torrent();
      var info = new ValueDictionary();
      info.Add("name", new ValueString(string.IsNullOrEmpty(magnet.Name) ? magnet.HashHex : magnet.Name));
      info.Add("length", new ValueNumber((long) sizeBytes));
      t.Data.Add("info", info);
      string? announce = null;
      foreach (var tr in magnet.Trackers)
        if (tr.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { announce = tr; break; }
      t.SetVirtual(magnet.InfoHash, sizeBytes, announce, magnet.Name);
      return t;
    }

    internal ulong totalLength { get; private set; }

    internal bool SingleFile => ((ValueDictionary) Data["info"]).Contains("length");

    internal ValueDictionary Data { get; private set; }

    internal ValueDictionary Info => (ValueDictionary) Data["info"];

    // Set for magnet/infohash-only torrents, where we have the hash but not the
    // "info" dictionary to compute it from.
    private byte[]? overrideHash;

    internal byte[] InfoHash {
      get {
        if (overrideHash != null) return overrideHash;
        return infohash ?? SHA1.HashData(Data["info"].Encode());
      }
    }

    /// <summary>
    /// Turns this into a "virtual" torrent built from a raw infohash and a
    /// user-supplied total size (magnet links carry neither piece data nor size).
    /// Enough to announce and scrape.
    /// </summary>
    internal void SetVirtual(byte[] infoHash, ulong length, string? announce, string? name) {
      overrideHash = infoHash;
      totalLength = length;
      if (!string.IsNullOrEmpty(announce)) Announce = announce;
      if (!string.IsNullOrEmpty(name)) Name = name;
    }

    [DisallowNull]
    internal string? Name {
      get =>
        // if (data.Contains("info") == false)
        // data.Add("info", new ValueDictionary());
        BEncode.String(((ValueDictionary) Data["info"])["name"]);

      set {
        if (Data.Contains("info") == false) Data.Add("info", new ValueDictionary());
        ((ValueDictionary) Data["info"]).SetStringValue("name", value);
        infohash = null; // the file's own bytes no longer describe this torrent
      }
    }

    [DisallowNull]
    internal string? Comment {
      get => BEncode.String(Data["comment"]);

      set => Data.SetStringValue("comment", value);
    }

    [DisallowNull]
    internal string? Announce {
      get => BEncode.String(Data["announce"]);

      set => Data.SetStringValue("announce", value);
    }

    /// <summary>
    /// Every distinct tracker URL this torrent lists: the primary <c>announce</c>
    /// plus each URL in the BEP-12 <c>announce-list</c> tiers, de-duplicated and in
    /// order (primary first). A real multi-tracker client announces to all of them;
    /// so does <see cref="SeedEngine"/> when this returns more than one. Empty when
    /// the torrent has no usable tracker.
    /// </summary>
    internal System.Collections.Generic.IReadOnlyList<string> AnnounceList {
      get {
        var list = new System.Collections.Generic.List<string>();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? u) {
          u = (u ?? string.Empty).Trim();
          if (u.Length > 0 && seen.Add(u)) list.Add(u);
        }

        if (Data != null && Data.Contains("announce")) Add(BEncode.String(Data["announce"]));
        try {
          // Index manually: ValueList is a self-enumerator (foreach would trip its
          // shared Position), so we never foreach it here.
          if (Data != null && Data.Contains("announce-list") && Data["announce-list"] is ValueList tiers) {
            for (var t = 0; t < tiers.Values.Count; t++) {
              if (tiers.Values[t] is ValueList urls)
                for (var u = 0; u < urls.Values.Count; u++)
                  if (urls.Values[u] is ValueString vs) Add(vs.String);
            }
          }
        }
        catch { /* a malformed announce-list must never break announcing */ }
        return list;
      }
    }

    [DisallowNull]
    internal string? CreatedBy {
      get => BEncode.String(Data["created by"]);

      set => Data.SetStringValue("created by", value);
    }

    [MemberNotNull(nameof(Data))]
    internal bool OpenTorrent(string localFilename) {
      var hasOpened = false;
      localTorrentFile = localFilename;
      Data = new ValueDictionary(); // clear any old data

      try {
        byte[] file;
        using (var fs = File.OpenRead(localFilename)) file = BoundedRead.ToEnd(fs, BEncode.MaxTorrentBytes);

        // Parse the BEncode .torrent file
        Data = BEncode.Parse(file) as ValueDictionary ?? throw new TorrentException("This is not a .torrent file.");

        // Check the torrent for its form, initialize this object
        LoadTorrent(file);

        hasOpened = true;
      }
      catch (IOException) {
        hasOpened = false;
      }

      return hasOpened;
    }

    private void ParsePieceHashes(byte[] hashdata) {
      var targetPieces = hashdata.Length / 20;
      pieces = 0; // reset! careful
      pieceArray = null;
      pieceArray = new Piece[targetPieces];
      while (pieces < targetPieces) {
        var p = new Piece(this, pieces);
        pieceArray[pieces] = p;
        pieces++;
      }
    }

    /// <summary>Piece count, or 0 when unknown (e.g. a magnet/virtual torrent).</summary>
    internal int PieceCount => pieceArray?.Length ?? 0;

    /// <summary>Bytes per piece (from the .torrent). 0 for a virtual torrent.</summary>
    internal long PieceLength => pieceLength;

    /// <summary>The raw concatenated 20-byte SHA-1 piece hashes, or null.</summary>
    internal byte[]? PieceHashesRaw {
      get {
        try { return ((ValueString) ((ValueDictionary) Data["info"])["pieces"]).Bytes; }
        catch { return null; }
      }
    }

    /// <summary>A field the torrent cannot do without, of the type it must have.</summary>
    private static T Require<T>(ValueDictionary d, string key) where T : class, IBEncodeValue =>
      d.Contains(key) && d[key] is T value ? value : throw new IncompleteTorrentData($"\"{key}\" is missing or is not what it should be");

    private void LoadTorrent(byte[] file) {
      if (Data.Contains("announce") == false) throw new IncompleteTorrentData("No tracker URL");

      if (Data.Contains("info") == false) throw new IncompleteTorrentData("No internal torrent information");

      var info = Require<ValueDictionary>(Data, "info");
      pieceLength = Require<ValueNumber>(info, "piece length").Integer;
      if (pieceLength <= 0) throw new IncompleteTorrentData("The piece length must be positive");

      if (info.Contains("pieces") == false) throw new IncompleteTorrentData("No piece hash data");

      var pieces = Require<ValueString>(info, "pieces");

      if (pieces.Length % 20 != 0) throw new IncompleteTorrentData("Missing or damaged piece hash codes");

      // Parse out the hash codes
      ParsePieceHashes(pieces.Bytes);

      // if (info.Contains("length") == true)

      // if (data.Contains("files") == true)
      // throw new Exception("This is not a single file");

      // SingleFile = true;

      // Determine what files are in the torrent
      if (SingleFile) ParseSingleFile();
      else ParseMultipleFiles();

      // Hashed as read, never re-encoded: whatever the key order, the text encoding or the
      // number formatting, this is the hash every other client computes.
      infohash = SHA1.HashData(file.AsSpan(info.Source));
    }

    private void ParseSingleFile() {
      AddFile(Require<ValueNumber>(Info, "length").Integer, Require<ValueString>(Info, "name").String);
    }

    private void ParseMultipleFiles() {
      PhysicalFiles = new Collection<TorrentFile>();
      foreach (var entry in Require<ValueList>(Info, "files").Values) {
        var file = entry as ValueDictionary ?? throw new IncompleteTorrentData("Damaged file list");
        var components = Require<ValueList>(file, "path").Values
          .Select(c => (c as ValueString ?? throw new IncompleteTorrentData("Damaged file path")).String);
        AddFile(Require<ValueNumber>(file, "length").Integer, string.Join("/", components));
      }
    }

    private void AddFile(long length, string path) {
      // The engine counts in signed 64-bit numbers.
      if (length < 0 || length > long.MaxValue - (long) totalLength) throw new IncompleteTorrentData("Impossible file size");
      totalLength += (ulong) length;
      if (path.Length == 0 || path.Contains('\0')) throw new IncompleteTorrentData("Unusable file name");
      if (path.Length > MaxPathChars) throw new IncompleteTorrentData($"A file path of {path.Length} characters");
      PhysicalFiles.Add(new TorrentFile(length, path));
    }
  }
}
