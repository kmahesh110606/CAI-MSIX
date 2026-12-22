using System.Buffers.Binary;
using NAudio.Wave;

internal enum CaptureResult { Speech, Silence, Unclear }

internal sealed class MicrophoneTurn
{
    const int SampleRate = 16000;
    const int FrameMs = 30;
    const int FrameBytes = SampleRate * FrameMs / 1000 * 2;
    const int PreRollFrames = 18;
    const int SpeechStartFrames = 4;
    const int InitialSilenceFrames = 12000 / FrameMs;
    const int EndSilenceFrames = 1350 / FrameMs;
    const int MaxSpeechFrames = 30000 / FrameMs;

    readonly Queue<byte[]> preRoll = new();
    readonly MemoryStream samples = new();
    double noiseFloor = .002;
    double previousInput, previousFiltered;
    int frames, speechFrames, voicedFrames, quietFrames;
    bool containedSound;

    public static async Task<CaptureResult> Record(string path, Action<int> meter)
    {
        using var mic = new WaveInEvent
        {
            DeviceNumber = -1,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = FrameMs
        };
        var capture = new MicrophoneTurn();
        using var samples = capture.samples;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ending = 0;
        void Stop()
        {
            if (Interlocked.Exchange(ref ending, 1) == 0) mic.StopRecording();
        }
        var frame = new byte[FrameBytes];
        var length = 0;
        mic.DataAvailable += (_, e) =>
        {
            for (var offset = 0; offset < e.BytesRecorded && Volatile.Read(ref ending) == 0;)
            {
                var count = Math.Min(e.BytesRecorded - offset, frame.Length - length);
                Buffer.BlockCopy(e.Buffer, offset, frame, length, count);
                offset += count;
                length += count;
                if (length < frame.Length) continue;
                length = 0;
                if (capture.Append(frame, meter)) Stop();
            }
        };
        mic.RecordingStopped += (_, e) =>
        {
            if (e.Exception != null) stopped.TrySetException(e.Exception);
            else stopped.TrySetResult();
        };
        mic.StartRecording();
        try { await stopped.Task.WaitAsync(TimeSpan.FromSeconds(45)); }
        catch (TimeoutException)
        {
            Stop();
            throw new InvalidOperationException("The Windows microphone stopped delivering audio.");
        }
        if (capture.speechFrames == 0)
            return capture.containedSound ? CaptureResult.Unclear : CaptureResult.Silence;
        using var output = new WaveFileWriter(path, mic.WaveFormat);
        var buffer = samples.ToArray();
        Normalize(buffer);
        output.Write(buffer, 0, buffer.Length);
        return CaptureResult.Speech;
    }

    bool Append(byte[] frame, Action<int> meter)
    {
        double sum = 0;
        for (var i = 0; i < frame.Length; i += 2)
        {
            var bytes = frame.AsSpan(i, 2);
            var sample = BinaryPrimitives.ReadInt16LittleEndian(bytes) / 32768d;
            // Remove DC bias and low-frequency handling noise without altering speech cadence.
            var filtered = .97 * (previousFiltered + sample - previousInput);
            previousInput = sample;
            previousFiltered = filtered;
            BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)Math.Clamp(filtered * 32768, short.MinValue, short.MaxValue));
            sum += filtered * filtered;
        }
        var volume = Math.Sqrt(sum / (frame.Length / 2));
        var hasVoice = volume > Math.Max(.0035, noiseFloor * (speechFrames == 0 ? 2.3 : 1.55) + .0012);
        if (frames++ % 3 == 0) meter(Math.Min(100, (int)(volume * 550)));
        if (speechFrames == 0)
        {
            if (!hasVoice)
                noiseFloor = Math.Min(.045, noiseFloor * .93 + volume * .07);
            containedSound |= hasVoice;
            voicedFrames = hasVoice ? voicedFrames + 1 : Math.Max(0, voicedFrames - 1);
            preRoll.Enqueue((byte[])frame.Clone());
            if (preRoll.Count > PreRollFrames) preRoll.Dequeue();
            if (voicedFrames < SpeechStartFrames) return frames >= InitialSilenceFrames;
            speechFrames = 1;
            foreach (var buffered in preRoll) samples.Write(buffered);
            preRoll.Clear();
            return false;
        }
        samples.Write(frame);
        quietFrames = hasVoice ? 0 : quietFrames + 1;
        return ++speechFrames >= MaxSpeechFrames || quietFrames >= EndSilenceFrames;
    }

    static void Normalize(byte[] buffer)
    {
        var peak = 0;
        for (var i = 0; i < buffer.Length; i += 2)
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i, 2))));
        if (peak == 0) return;
        var gain = Math.Clamp(22500d / peak, 1, 8);
        for (var i = 0; i < buffer.Length; i += 2)
        {
            var bytes = buffer.AsSpan(i, 2);
            var value = BinaryPrimitives.ReadInt16LittleEndian(bytes);
            BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)Math.Clamp(value * gain, short.MinValue, short.MaxValue));
        }
    }
}
