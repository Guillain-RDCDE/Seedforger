using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Seedforger.BitTorrent;
using Seedforger.Net;
using Xunit;

namespace Seedforger.Tests {

  /// <summary>
  /// Tracker replies and .torrent files come from strangers. Whatever they hold, reading
  /// them ends quickly, in a value or in a clear error: no hang, no crash, no allocation
  /// out of proportion with the input.
  /// </summary>
  public class UntrustedInputTests {
    static UntrustedInputTests() { Encodings.Register(); }

    private const string Reply = "d8:completei5e10:incompletei3e8:intervali1800e5:peers6:abcdefe";

    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);

    private static string Str(string latin1) => latin1.Length + ":" + latin1;

    private static string Utf8AsLatin1(string s) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(s));

    private static string Repeat(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

    /// <summary>Runs off the test thread, so that a hang fails instead of blocking the run.</summary>
    private static T Quickly<T>(Func<T> action, int seconds = 30) {
      // A thread of its own: on a busy runner the pool can take seconds to hand one out.
      var run = Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
      Assert.True(((IAsyncResult) run).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(seconds)), "still running");
      return run.GetAwaiter().GetResult();
    }

    private static TorrentException Rejected(byte[] data) =>
      Quickly(() => Assert.ThrowsAny<TorrentException>(() => BEncode.Parse(data)));

    private static Torrent Load(byte[] file) {
      var path = Path.Combine(Path.GetTempPath(), "sf_untrusted_" + Guid.NewGuid().ToString("N") + ".torrent");
      File.WriteAllBytes(path, file);
      try { return Quickly(() => new Torrent(path)); } finally { File.Delete(path); }
    }

    private static Torrent LoadInfo(string info) => Load(Latin1("d" + Str("announce") + Str("http://t.test/a") + Str("info") + info + "e"));

    private static string Info(string name) =>
      "d" + Str("length") + "i100e" + Str("name") + Str(name) + Str("piece length") + "i16384e" + Str("pieces") + Str(new string('\xE9', 20)) + "e";

    // ---- the bencode reader ----

    [Fact]
    public void EveryTruncation_IsAnError() {
      Assert.IsType<ValueDictionary>(BEncode.Parse(Latin1(Reply)));
      for (var cut = 0; cut < Reply.Length; cut++) Rejected(Latin1(Reply[..cut]));
    }

    [Theory]
    [InlineData("l")]
    [InlineData("d1:a")]
    public void EndlessNesting_IsAnError(string opening) =>
      Assert.Contains("nested too deeply", Rejected(Latin1(Repeat(opening, 1_000_000))).Message);

    [Fact]
    public void NestingUpToTheLimit_IsRead() {
      var closed = Repeat("l", BEncode.MaxDepth) + Repeat("e", BEncode.MaxDepth);
      Assert.IsType<ValueList>(BEncode.Parse(Latin1(closed)));
      Rejected(Latin1("l" + closed + "e"));
    }

    [Theory]
    [InlineData("1900000000:")]
    [InlineData("2147483647:abc")]
    [InlineData("99999999999999999999999999:abc")]
    [InlineData("d1900000000:")]
    public void AGiantLength_AllocatesNothing(string input) {
      var data = Latin1(input);
      Rejected(data);
      var before = GC.GetAllocatedBytesForCurrentThread();
      try { BEncode.Parse(data); } catch (TorrentException) { }
      Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("e")]
    [InlineData("-1:a")]
    [InlineData("1x:a")]
    [InlineData("\xB2:ab")]      // a digit for char.IsNumber, not for bencode
    [InlineData("ie")]
    [InlineData("i-e")]
    [InlineData("i1.5e")]
    [InlineData("i+1e")]
    [InlineData("i 1e")]
    [InlineData("i9223372036854775808e")]
    [InlineData("di1ei2ee")]
    [InlineData("d1:ae")]
    public void MalformedValues_AreErrors(string input) => Rejected(Latin1(input));

    [Fact]
    public void MoreValuesThanAllowed_IsAnError() {
      Assert.IsType<ValueList>(BEncode.Parse(Latin1("l0:0:e"), maxValues: 3));
      var ex = Assert.Throws<TorrentException>(() => BEncode.Parse(Latin1("l0:0:0:e"), maxValues: 3));
      Assert.Contains("too many values", ex.Message);
    }

    [Fact]
    public void WhatFollowsTheValue_IsIgnored() =>
      Assert.Equal(5, Announce.ParseBody(Latin1(Reply + "\r\n")).Seeders);

    // ---- .torrent files ----

    [Fact]
    public void EveryTruncationOfATorrent_IsAnError() {
      var file = Latin1("d" + Str("announce") + Str("http://t.test/a") + Str("info") + Info("a.bin") + "e");
      Assert.Equal("a.bin", Load(file).Name);
      for (var cut = 0; cut < file.Length; cut++) {
        var part = file[..cut];
        Assert.ThrowsAny<TorrentException>(() => Load(part));
      }
    }

    [Theory]
    [InlineData("i1e")]
    [InlineData("de")]
    [InlineData("d6:lengthi1e4:name1:a12:piece lengthi0e6:pieces0:e")]
    [InlineData("d6:lengthi1e4:name1:a12:piece lengthi1e6:piecesi1ee")]
    [InlineData("d6:lengthi1e4:name1:a12:piece lengthi1e6:pieces1:xe")]
    [InlineData("d6:lengthi-1e4:name1:a12:piece lengthi1e6:pieces0:e")]
    [InlineData("d6:length1:x4:name1:a12:piece lengthi1e6:pieces0:e")]
    [InlineData("d6:lengthi1e4:name0:12:piece lengthi1e6:pieces0:e")]
    [InlineData("d6:lengthi1e12:piece lengthi1e6:pieces0:e")]
    [InlineData("d4:name1:a12:piece lengthi1e6:pieces0:e")]
    [InlineData("d5:filesli1ee4:name1:a12:piece lengthi1e6:pieces0:e")]
    [InlineData("d5:filesld6:lengthi1e4:pathli1eeee4:name1:a12:piece lengthi1e6:pieces0:e")]
    [InlineData("d5:filesld6:lengthi9223372036854775807e4:pathl1:aeed6:lengthi1e4:pathl1:beee4:name1:a12:piece lengthi1e6:pieces0:e")]
    public void ATorrentWithUnusableInfo_IsAClearError(string info) =>
      Assert.ThrowsAny<TorrentException>(() => LoadInfo(info));

    private static string InfoWithPathOf(int components) =>
      "d5:filesld6:lengthi1e4:pathl" + Repeat("1:a", components) + "eee4:name1:a12:piece lengthi1e6:pieces0:e";

    [Fact]
    public void AFilePath_IsReadUpToTheLimit() {
      var files = LoadInfo(InfoWithPathOf(16_384)).PhysicalFiles; // "a/a/…/a"
      Assert.Equal(Torrent.MaxPathChars, files[0].Path.Length);
      Assert.Equal("a", files[0].Name);
      Assert.Equal(1, files[0].Length);
      Assert.ThrowsAny<TorrentException>(() => LoadInfo(InfoWithPathOf(16_385)));
    }

    // Joining the components one by one would copy hundreds of gigabytes.
    [Fact]
    public void AnAbsurdFilePath_IsRefusedQuickly() =>
      Assert.Contains("file path", Assert.ThrowsAny<TorrentException>(() => LoadInfo(InfoWithPathOf(500_000))).Message);

    [Fact]
    public void AnAnnounceListOfManyTrackers_IsReadQuickly() {
      var urls = string.Concat(Enumerable.Range(0, 200_000).Select(i => Str("http://t" + i)));
      var t = Load(Latin1("d" + Str("announce") + Str("http://t0") + Str("announce-list") + "ll" + urls + "ee" + Str("info") + Info("a") + "e"));
      Assert.Equal(200_000, Quickly(() => t.AnnounceList).Count);
    }

    [Fact]
    public void Names_AreUtf8_OrWindows1252WhenTheyAreNot() {
      const string name = "Été à Noël – 東京.iso";
      Assert.Equal(name, LoadInfo(Info(Utf8AsLatin1(name))).Name);
      Assert.Equal("Été.iso", LoadInfo(Info("\xC9t\xE9.iso")).Name);
    }

    // The expected values were computed by the re-encoding code this reader replaced, and
    // are the SHA-1 of the info bytes: the hash of a valid torrent must never change.
    [Theory]
    [InlineData("sample", "dbccc860255ca6533a56aae9100b9cd4bda771be")]
    [InlineData("utf8", "ef1704316327915d0b9f9038603c1a52ab5f32be")]
    [InlineData("1252", "a50cffe17dd230dc8b0b477368c1bfd7de1b9f05")]
    [InlineData("unsorted", "c25f6eca0c5956e1373a240fcdf7d4a72ec5bbdc")]
    [InlineData("multi", "7b49ec9f7c9a81f0bb0ebe7a03f813c41486d464")]
    public void InfoHash_IsTheHashOfTheBytesInTheFile(string sample, string expected) {
      var info = sample switch {
        "sample" => Info("sample.bin"),
        "utf8" => Info(Utf8AsLatin1("Été à Noël – 東京.iso")),
        "1252" => Info("\xC9t\xE9 \x81\x8D\x8F\x90\x9D.iso"),
        "unsorted" => "d" + Str("pieces") + Str(new string('\0', 20)) + Str("piece length") + "i16384e" + Str("name") + Str("z") + Str("length") + "i1e" + Str("\xE9\xFF") + "i-7ee",
        _ => "d5:filesld6:lengthi1e4:pathl1:a1:\xE9" + "eed6:lengthi2e4:pathl1:beee4:name1:m12:piece lengthi16384e6:pieces0:e",
      };
      Assert.Equal(expected, Hex.Lower(SHA1.HashData(Latin1(info))));
      var t = LoadInfo(info);
      Assert.Equal(expected, Hex.Lower(t.InfoHash));
      _ = t.Name;
      Assert.Equal(expected, Hex.Lower(t.InfoHash));
    }

    [Fact]
    public void InfoHash_IgnoresHowWeWouldHaveWrittenIt() {
      // Not canonical, so re-encoding would hash something else than the other clients do.
      var info = Info("a").Replace("i100e", "i0100e");
      Assert.Equal(Hex.Lower(SHA1.HashData(Latin1(info))), Hex.Lower(LoadInfo(info).InfoHash));
    }

    // ---- tracker replies ----

    private static byte[] Http(string headers, byte[] body) => Latin1("HTTP/1.1 200 OK\r\n" + headers + "\r\n").Concat(body).ToArray();

    private static byte[] Gzip(byte[] data) {
      using var ms = new MemoryStream();
      using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(data);
      return ms.ToArray();
    }

    private static byte[] Plain => Http("", Latin1(Reply));
    private static byte[] Chunked => Http("Transfer-Encoding: chunked\r\n", Latin1("a\r\n" + Reply[..10] + "\r\n" + (Reply.Length - 10).ToString("x") + ";x=y\r\n" + Reply[10..] + "\r\n0\r\n\r\n"));
    private static byte[] Gzipped => Http("Content-Encoding: gzip\r\n", Gzip(Latin1(Reply)));

    private static byte[] LowerCaseHeaders(byte[] raw) {
      var text = Encoding.Latin1.GetString(raw);
      var body = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
      return Latin1(text[..body].Replace("-Encoding", "-encoding").Replace("Content", "content").Replace("Transfer", "transfer") + text[body..]);
    }

    /// <summary>The decoded answer, or null when it is refused with a reason.</summary>
    private static Announce.Result ReadHttp(byte[] raw) => Quickly(() => {
      try {
        var response = new TrackerResponse(new MemoryStream(raw));
        if (response.Dict != null) return Announce.FromDict(response.Dict);
        Assert.False(string.IsNullOrEmpty(response.Error));
      }
      catch (InvalidDataException) { }
      return null;
    });

    [Fact]
    public void AWholeReply_IsRead_PlainChunkedOrCompressed() {
      foreach (var raw in new[] { Plain, Chunked, Gzipped, Http("Content-Encoding: gzip\r\n", Latin1(Reply)), Http("X-Name: \xE9t\xE9\r\n", Latin1(Reply)), LowerCaseHeaders(Chunked), LowerCaseHeaders(Gzipped) }) {
        var r = ReadHttp(raw);
        Assert.NotNull(r);
        Assert.Equal((5, 3, 1800), (r.Seeders, r.Leechers, r.Interval));
      }
    }

    [Fact]
    public void AReplyCutAnywhere_IsNeverHalfRead() {
      foreach (var raw in new[] { Plain, Chunked, Gzipped })
        for (var cut = 0; cut < raw.Length; cut++) {
          var r = ReadHttp(raw[..cut]);
          if (r != null) Assert.Equal((5, 3, 1800), (r.Seeders, r.Leechers, r.Interval)); // only the framing was lost
        }
    }

    [Theory]
    [InlineData("7fffffff")]
    [InlineData("ffffffff")]
    [InlineData("zz")]
    [InlineData("")]
    public void AnAbsurdChunkSize_IsAnErrorAndAllocatesNothing(string size) {
      var raw = Http("Transfer-Encoding: chunked\r\n", Latin1(size + "\r\nd1:a"));
      Assert.Null(ReadHttp(raw));
      var before = GC.GetAllocatedBytesForCurrentThread();
      _ = new TrackerResponse(new MemoryStream(raw));
      Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
    }

    [Fact]
    public void ACompressionBomb_IsAnError() {
      var bomb = Http("Content-Encoding: gzip\r\n", Gzip(new byte[50_000_000]));
      Assert.Contains("larger than", Quickly(() => new TrackerResponse(new MemoryStream(bomb))).Error);
    }

    [Fact]
    public void AReplyWithoutALineBreak_IsAnError() => Assert.Null(ReadHttp(Latin1("HTTP/1.1 200 OK")));

    [Fact]
    public void ATrickle_IsCutOff() {
      var ex = Quickly(() => Assert.Throws<InvalidDataException>(() => BoundedRead.ToEnd(new Trickle(), 1_000_000, TimeSpan.FromMilliseconds(200))));
      Assert.Contains("still arriving", ex.Message);
    }

    // ---- end to end ----

    [Fact]
    public void ATrackerThatCutsItsReplies_LetsTheEngineStartAndStop() {
      var reply = Http("Content-Type: text/plain\r\n", Latin1(Reply));
      using var tracker = new RawTracker(s => { });
      for (var cut = 0; cut <= reply.Length; cut++) {
        var part = reply[..cut];
        tracker.Answer = s => s.Write(part);
        tracker.Requests.Clear();
        using var engine = EngineFor(tracker);
        Assert.True(Quickly(() => { engine.Start(); return engine.IsRunning; }));
        Assert.Equal(cut == reply.Length ? 5 : -1, engine.SeederCount);
        Quickly(() => { engine.Stop(); return true; });
        Assert.Equal(SeedState.Stopped, engine.State);
        Assert.Equal(2, tracker.Requests.Count);
        Assert.Contains("event=started", tracker.Requests[0]);
        Assert.Contains("event=stopped", tracker.Requests[1]);
      }
    }

    [Fact]
    public void AnEndlessReply_IsGivenUp_WithoutAskingAgain() {
      using var tracker = new RawTracker(s => { var junk = new byte[64 * 1024]; while (true) s.Write(junk); });
      var lines = new List<string>();
      var resp = Quickly(() => TrackerTransport.Fetch(new Uri($"http://127.0.0.1:{tracker.Port}/a"),
        TorrentClientFactory.GetClient("qBittorrent 5.2.4"), ProxySettings.None, lines.Add));
      Assert.Null(resp);
      Assert.Contains(lines, l => l.Contains("larger than"));
      Assert.Single(tracker.Requests);
    }

    [Theory]
    [InlineData("/relative")]
    [InlineData("file:///etc/hosts")]
    [InlineData("http://")]
    public void ARedirectToNowhere_IsAnErrorNotAnException(string location) {
      using var tracker = new RawTracker(s => s.Write(Latin1("HTTP/1.1 302 Found\r\nLocation: " + location + "\r\n\r\n")));
      var lines = new List<string>();
      Assert.Null(Quickly(() => TrackerTransport.Fetch(new Uri($"http://127.0.0.1:{tracker.Port}/a"),
        TorrentClientFactory.GetClient("qBittorrent 5.2.4"), ProxySettings.None, lines.Add)));
      Assert.Contains(lines, l => l.Contains("unusable address"));
    }

    [Theory]
    [InlineData("8:intervali2147483647e")]
    [InlineData("12:min intervali2147483647e")]
    public void AnAbsurdInterval_DoesNotBreakTheSchedule(string field) {
      using var tracker = new RawTracker(s => s.Write(Http("", Latin1("d" + field + "e"))));
      using var engine = EngineFor(tracker);
      Quickly(() => { engine.Start(); return true; });
      Assert.True(engine.IsRunning);
      Assert.True(engine.UntilNextAnnounce > TimeSpan.FromDays(40));
      engine.Stop();
    }

    private static SeedEngine EngineFor(RawTracker tracker) {
      var path = TorrentBuilder.Write($"http://127.0.0.1:{tracker.Port}/announce", null);
      try {
        return new SeedEngine(new SeedOptions {
          Torrent = new Torrent(path), Client = TorrentClientFactory.GetClient("qBittorrent 5.2.4"), OpenPeerPort = false,
        });
      }
      finally { File.Delete(path); }
    }

    /// <summary>One byte every 20 ms, for ever.</summary>
    private sealed class Trickle : MemoryStream {
      public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(20); return 1; }
    }

    /// <summary>Reads a request, lets <see cref="Answer"/> write whatever it wants, hangs up.</summary>
    private sealed class RawTracker : IDisposable {
      private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
      internal volatile Action<Stream> Answer;
      internal readonly List<string> Requests = new List<string>();
      internal int Port { get; }

      internal RawTracker(Action<Stream> answer) {
        Answer = answer;
        listener.Start();
        Port = ((IPEndPoint) listener.LocalEndpoint).Port;
        new Thread(() => {
          while (true) {
            TcpClient c;
            try { c = listener.AcceptTcpClient(); } catch { return; }
            using (c)
              try {
                var s = c.GetStream();
                Requests.Add(FakeHttpServer.ReadHead(s));
                Answer(s);
              }
              catch (IOException) { }
          }
        }) { IsBackground = true }.Start();
      }

      public void Dispose() => listener.Stop();
    }
  }
}
