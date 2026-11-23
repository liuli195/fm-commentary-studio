using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FmAiCommentary;

internal sealed class WavePcm
{
    private const uint Riff = 0x46464952;
    private const uint Wave = 0x45564157;
    private const uint Format = 0x20746d66;
    private const uint Data = 0x61746164;

    internal int Channels { get; }
    internal int SampleRate { get; }
    internal float[] Samples { get; }

    private WavePcm(int channels, int sampleRate, float[] samples)
    {
        Channels = channels;
        SampleRate = sampleRate;
        Samples = samples;
    }

    internal static WavePcm Join(IReadOnlyList<WavePcm> parts)
    {
        var samples = new float[parts.Sum(part => part.Samples.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Array.Copy(part.Samples, 0, samples, offset, part.Samples.Length);
            offset += part.Samples.Length;
        }
        return new WavePcm(parts[0].Channels, parts[0].SampleRate, samples);
    }

    internal static byte[] WrapMono16(MemoryStream samples, int sampleRate)
    {
        var size = checked((int)samples.Length);
        using var stream = new MemoryStream(size + 44);
        using var writer = new BinaryWriter(stream);
        writer.Write(Riff);
        writer.Write(size + 36);
        writer.Write(Wave);
        writer.Write(Format);
        writer.Write(16);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * sizeof(short));
        writer.Write((ushort)sizeof(short));
        writer.Write((ushort)16);
        writer.Write(Data);
        writer.Write(size);
        samples.WriteTo(stream);
        return stream.ToArray();
    }

    internal static WavePcm Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (stream.Length - stream.Position < 12 || reader.ReadUInt32() != Riff)
            throw new InvalidDataException("录音缺少 WAV 文件头。");

        var riffSize = reader.ReadUInt32();
        var limit = stream.Position + riffSize;
        if (limit > stream.Length || limit - stream.Position < sizeof(uint) || reader.ReadUInt32() != Wave)
            throw new InvalidDataException("WAV 文件头无效或录音已截断。");

        int channels = 0;
        int sampleRate = 0;
        long dataPosition = 0;
        uint dataSize = 0;
        while (limit - stream.Position >= 8)
        {
            var chunk = reader.ReadUInt32();
            var size = reader.ReadUInt32();
            var next = stream.Position + size + (size % 2);
            if (next > limit)
                throw new InvalidDataException("WAV 数据块已截断。");

            if (chunk == Format)
            {
                if (size < 16 || reader.ReadUInt16() != 1)
                    throw new InvalidDataException("测试包需要未压缩的 PCM WAV 录音。");
                channels = reader.ReadUInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadUInt32();
                var blockAlign = reader.ReadUInt16();
                var bitsPerSample = reader.ReadUInt16();
                if (channels is < 1 or > 2 || sampleRate <= 0 ||
                    bitsPerSample != 16 || blockAlign != channels * sizeof(short))
                    throw new InvalidDataException("测试包需要 16 位单声道或双声道 WAV 录音。");
            }
            else if (chunk == Data)
            {
                dataPosition = stream.Position;
                dataSize = size;
            }

            stream.Position = next;
        }

        if (channels == 0 || dataSize == 0 || dataSize % (channels * sizeof(short)) != 0)
            throw new InvalidDataException("WAV 录音缺少有效声音数据。");

        stream.Position = dataPosition;
        var samples = new float[dataSize / sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = reader.ReadInt16() / 32768f;
        return new WavePcm(channels, sampleRate, samples);
    }
}
