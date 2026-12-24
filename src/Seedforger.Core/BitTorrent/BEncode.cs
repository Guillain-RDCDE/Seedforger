using System;
using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;

namespace Seedforger.BitTorrent {
  internal interface IBEncodeValue {
    byte[] Encode();
  }

  internal class TorrentException : Exception {
    internal TorrentException(string message)
      : base(message) {
    }
  }

  internal class ValueList : IBEncodeValue, IEnumerable, IEnumerator {
    internal Collection<IBEncodeValue> values;

    internal int Position = -1;

    public IEnumerator GetEnumerator() {
      return this;
    }

    /* Needed since Implementing IEnumerator*/

    public bool MoveNext() {
      if (Position < values.Count - 1) {
        ++Position;
        return true;
      }

      return false;
    }

    public void Reset() {
      Position = -1;
    }

    public object Current => values[Position];

    internal ValueList() {
      values = new Collection<IBEncodeValue>();
    }

    internal void Add(IBEncodeValue value) {
      values.Add(value);
    }

    internal Collection<IBEncodeValue> Values {
      get => values;

      set {
        values.Clear();
        foreach (var val in value) {
          value.Add(val);
        }
      }
    }

    internal IBEncodeValue this[int index] {
      get => values[index];

      set => values[index] = value;
    }

    public byte[] Encode() {
      var bytes = new Collection<byte>();
      bytes.Add((byte) 'l');

      foreach (var member in values)
      foreach (var b in member.Encode())
        bytes.Add(b);

      bytes.Add((byte) 'e');
      var newBytes = new Byte[bytes.Count];

      for (var i = 0; i < bytes.Count; i++) newBytes[i] = bytes[i];

      return newBytes;
    }
  }

  internal class ValueString : IBEncodeValue {
    // Decoded on first use: most strings are raw bytes (piece hashes, compact peers).
    private string? v;

    /// <summary>Length in bytes, as in the bencoded form.</summary>
    internal int Length => Bytes.Length;

    internal byte[] Bytes { get; private set; }

    /// <summary>The bytes read as text: UTF-8, or Windows-1252 when they are not valid UTF-8.</summary>
    internal string String {
      get => v ??= Encodings.Decode(Bytes);

      set {
        v = value;
        Bytes = Encoding.UTF8.GetBytes(value);
      }
    }

    public byte[] Encode() {
      var prefix = Encoding.ASCII.GetBytes(Bytes.Length + ":");
      var newBytes = new byte[prefix.Length + Bytes.Length];
      prefix.CopyTo(newBytes, 0);
      Bytes.CopyTo(newBytes, prefix.Length);
      return newBytes;
    }

    internal ValueString(string StringValue) {
      v = StringValue;
      Bytes = Encoding.UTF8.GetBytes(StringValue);
    }

    internal ValueString(byte[] bytes) {
      Bytes = bytes;
    }
  }

  internal class ValueNumber : IBEncodeValue {
    // Empty until Parse (or the String setter) fills them in.
    private string v = "";

    private byte[] data = Array.Empty<byte>();

    internal string String {
      get => v;

      set {
        v = value;
        data = Encoding.GetEncoding(1252).GetBytes(v);
      }
    }

    internal Int64 Integer {
      get => Int64.Parse(v);

      set => String = value.ToString();
    }

    public byte[] Encode() {
      var newByte = new Byte[data.Length + 2];
      newByte[0] = (byte) 'i';
      for (var i = 0; i < data.Length; i++) newByte[i + 1] = data[i];
      newByte[data.Length + 1] = (byte) 'e';
      return newByte;
    }

    internal ValueNumber(Int64 number) {
      v = number.ToString();
      String = v;
    }
  }

  /// <summary>
  /// The bencode reader. Everything it reads comes from a tracker or a file somebody
  /// else made, so nothing in it is trusted: a length is checked against the bytes
  /// really there before anything is allocated, nesting and the number of values are
  /// bounded, and any malformed input ends in a <see cref="TorrentException"/>.
  /// </summary>
  internal static class BEncode {

    /// <summary>Largest .torrent accepted.</summary>
    internal const int MaxTorrentBytes = 64 * 1024 * 1024;

    // Real files nest a handful of levels; a v2 "file tree" adds one per folder.
    internal const int MaxDepth = 100;

    // A value costs far more memory than the two bytes it can take in the input.
    internal const int MaxValues = 3_000_000;

    /// <summary>Reads the first value of <paramref name="d"/>; what follows it is ignored.</summary>
    internal static IBEncodeValue Parse(Stream d) => Parse(BoundedRead.ToEnd(d, MaxTorrentBytes));

    internal static IBEncodeValue Parse(byte[] data, int maxValues = MaxValues) => new Reader(data, maxValues).ReadValue(0);

    internal static string? String(IBEncodeValue? v) {
      if (v is ValueString) return ((ValueString) v).String;
      else if (v is ValueNumber) return ((ValueNumber) v).String;
      else return null;
    }

    private sealed class Reader {
      private readonly byte[] data;
      private int position;
      private int valuesLeft;

      internal Reader(byte[] data, int maxValues) {
        this.data = data;
        valuesLeft = maxValues;
      }

      internal IBEncodeValue ReadValue(int depth) {
        if (--valuesLeft < 0) throw Malformed("too many values");
        switch (Peek()) {
          case (byte) 'd': return ReadDictionary(depth);
          case (byte) 'l': return ReadList(depth);
          case (byte) 'i': return ReadNumber();
          default: return new ValueString(ReadBytes());
        }
      }

      private ValueDictionary ReadDictionary(int depth) {
        if (depth >= MaxDepth) throw Malformed("nested too deeply");
        var start = position++;
        var dictionary = new ValueDictionary();
        while (Peek() != 'e') {
          var key = ValueDictionary.KeyEncoding.GetString(ReadBytes());
          dictionary[key] = ReadValue(depth + 1); // a repeated key: the last one wins
        }

        position++;
        dictionary.Source = start..position;
        return dictionary;
      }

      private ValueList ReadList(int depth) {
        if (depth >= MaxDepth) throw Malformed("nested too deeply");
        position++;
        var list = new ValueList();
        while (Peek() != 'e') list.Add(ReadValue(depth + 1));
        position++;
        return list;
      }

      private ValueNumber ReadNumber() {
        var start = ++position;
        if (Peek() == '-') position++;
        var digits = position;
        while (char.IsAsciiDigit((char) Peek())) position++;
        if (Peek() != 'e' || position == digits) throw Malformed("not an integer");
        if (!long.TryParse(data.AsSpan(start, position - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
          throw Malformed("integer out of range");
        position++;
        return new ValueNumber(number);
      }

      private byte[] ReadBytes() {
        if (!char.IsAsciiDigit((char) Peek())) throw Malformed("a value or a string length was expected");
        long length = 0;
        for (; char.IsAsciiDigit((char) Peek()); position++) {
          length = length * 10 + (data[position] - '0');
          if (length > int.MaxValue) throw Malformed("string length out of range");
        }

        if (Peek() != ':') throw Malformed("a string length must end with ':'");
        position++;
        var left = data.Length - position;
        if (length > left) throw Malformed($"a string of {length} bytes is announced but only {left} are left");
        var bytes = data.AsSpan(position, (int) length).ToArray();
        position += (int) length;
        return bytes;
      }

      private byte Peek() => position < data.Length ? data[position] : throw Malformed("the data ends too early");

      private TorrentException Malformed(string why) => new TorrentException($"Malformed bencoded data at byte {position}: {why}.");
    }
  }
}
