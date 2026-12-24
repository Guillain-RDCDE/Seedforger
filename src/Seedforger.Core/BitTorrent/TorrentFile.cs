namespace Seedforger.BitTorrent {
  /// <summary>A file as the torrent describes it. The path is never handed to the system
  /// here: what it accepts differs between Windows, Linux and macOS.</summary>
  internal class TorrentFile {
    internal TorrentFile(long length, string path) {
      Length = length;
      Path = path;
    }

    internal long Length { get; }

    internal string Path { get; }

    internal string Name => Path[(Path.LastIndexOf('/') + 1)..];
  }
}
