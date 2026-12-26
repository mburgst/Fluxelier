using System.Buffers.Binary;
using System.Text;

namespace Fluxelier.Media;

/// <summary>
/// The smallest AVI stream that carries raw images and sound through one pipe. With two pipes FFmpeg would hold back
/// the images until sound of the same moment has arrived. Sizes of zero mean that the length is not known.
/// </summary>
internal static class RawAvi
{
    internal const int SoundFrameBytes = RecordingSound.Channels * sizeof(short);
    private const string Format = "RGBA";

    internal static byte[] Header(int width, int height, int framesPerSecond, bool sound)
    {
        var imageBytes = width * height * 4;
        var video = List("strl",
            Chunk("strh", Bytes("vids", Format, 0, (short)0, (short)0, 0, 1, framesPerSecond, 0, 0, imageBytes, -1, 0,
                (short)0, (short)0, (short)width, (short)height)),
            Chunk("strf", Bytes(40, width, height, (short)1, (short)32, Format, imageBytes, 0, 0, 0, 0)));
        const int rate = RecordingSound.SampleRate;
        var audio = sound ? List("strl",
            Chunk("strh", Bytes("auds", 0, 0, (short)0, (short)0, 0, SoundFrameBytes, rate * SoundFrameBytes, 0, 0, 0, -1, SoundFrameBytes,
                (short)0, (short)0, (short)0, (short)0)),
            Chunk("strf", Bytes((short)1, (short)RecordingSound.Channels, rate, rate * SoundFrameBytes, (short)SoundFrameBytes, (short)16, (short)0))) : [];
        const int interleaved = 0x100;
        var header = List("hdrl", Chunk("avih", Bytes(1_000_000 / framesPerSecond, 0, 0, interleaved, 0, 0, sound ? 2 : 1, 0,
            width, height, 0, 0, 0, 0)), video, audio);
        return [.. Bytes("RIFF", 0, "AVI "), .. header, .. Bytes("LIST", 0, "movi")];
    }

    internal static byte[] ImageChunk(int bytes) => Bytes("00dc", bytes);
    internal static byte[] SoundChunk(int bytes) => Bytes("01wb", bytes);

    private static byte[] List(string type, params byte[][] parts) => Chunk("LIST", [.. Bytes(type), .. parts.SelectMany(part => part)]);
    private static byte[] Chunk(string name, byte[] content) => [.. Bytes(name, content.Length), .. content, .. new byte[content.Length & 1]];

    private static byte[] Bytes(params object[] values)
    {
        using var stream = new MemoryStream();
        Span<byte> buffer = stackalloc byte[4];
        foreach (var value in values)
        {
            switch (value)
            {
                case string text: stream.Write(Encoding.ASCII.GetBytes(text)); break;
                case short number: BinaryPrimitives.WriteInt16LittleEndian(buffer, number); stream.Write(buffer[..2]); break;
                case int number: BinaryPrimitives.WriteInt32LittleEndian(buffer, number); stream.Write(buffer); break;
                default: throw new ArgumentException("Unsupported header value.", nameof(values));
            }
        }
        return stream.ToArray();
    }
}
