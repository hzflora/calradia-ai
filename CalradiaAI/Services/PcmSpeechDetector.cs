using System.Buffers.Binary;

namespace CalradiaAI.Services;

internal sealed class PcmSpeechDetector
{
    // A small energy gate for 16 kHz mono PCM, not a speech classifier.
    private int _audibleSamples;
    public int SampleCount { get; private set; }
    public bool HasAudibleInput => _audibleSamples >= 320;

    public void Add(ReadOnlySpan<byte> pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            if (Math.Abs(sample) >= 160) _audibleSamples++;
            SampleCount++;
        }
    }
}