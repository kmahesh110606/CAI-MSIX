using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Whisper.net;

Console.OutputEncoding = new UTF8Encoding(false);
Console.InputEncoding = new UTF8Encoding(false);
var outputLock = new object();
void Report(string kind, string? text = null, int? level = null)
{
    lock (outputLock)
        Console.WriteLine(JsonSerializer.Serialize(new { kind, text, level }));
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
var scratch = Option("--session-dir") ?? Path.Combine(Path.GetTempPath(), "CAI Voice", Guid.NewGuid().ToString("N"));
var modelFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CAI Desktop", "Speech");
var baseline = (File: "ggml-base-q5_1.bin", Bytes: 59707625L,
    Hash: "422f1ae452ade6f30a004d7e5c6a43195e4433bc370bf23fac9cc591f01a8898");
var accurate = (File: "ggml-small-q5_1.bin", Bytes: 190085487L,
    Hash: "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb");
async Task<string> Prepare((string File, long Bytes, string Hash) model)
{
    Directory.CreateDirectory(modelFolder);
    var path = Path.Combine(modelFolder, model.File);
    if (File.Exists(path) && new FileInfo(path).Length == model.Bytes) return path;

    var stage = path + "." + Guid.NewGuid().ToString("N") + ".partial";
    try
    {
        Report("preparing", "Downloading the offline speech model…");
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var response = await client.GetAsync("https://huggingface.co/ggerganov/whisper.cpp/resolve/" +
            "f281eb45af861ab5e5297d23694b7d46e090c02c/" + model.File, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
        await using (var target = File.Create(stage))
        {
            var buffer = new byte[128 * 1024];
            int count, shown = -5;
            while ((count = await source.ReadAsync(buffer, timeout.Token)) != 0)
            {
                if (target.Position + count > model.Bytes) throw new InvalidDataException("Unexpected speech model size.");
                hash.AppendData(buffer, 0, count);
                await target.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                var percent = (int)(target.Position * 100 / model.Bytes);
                if (percent < shown + 5 && percent != 100) continue;
                shown = percent;
                Report("preparing", $"Downloading offline speech · {percent}%");
            }
            if (target.Position != model.Bytes || !Convert.ToHexString(hash.GetHashAndReset()).Equals(model.Hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The offline speech model failed verification.");
        }
        File.Move(stage, path, overwrite: true);
        return path;
    }
    finally { File.Delete(stage); }
}
try
{
    Report("preparing", "Loading offline speech recognition…");
    bool highAccuracy = Option("--quality") == "accurate";
    string modelPath;
    try { modelPath = await Prepare(highAccuracy ? accurate : baseline); }
    catch (Exception) when (highAccuracy)
    {
        highAccuracy = false;
        modelPath = await Prepare(baseline);
    }
    var language = Option("--language");
    using var factory = WhisperFactory.FromPath(modelPath);
    await using var audio = factory.CreateBuilder().WithLanguage(language?.Length == 2 ? language : "auto")
        .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8)).Build();

    async Task<string> Transcribe(string path)
    {
        var result = new StringBuilder();
        using var file = File.OpenRead(path);
        await foreach (var item in audio.ProcessAsync(file))
        {
            if (result.Length > 0) result.Append(' ');
            result.Append(item.Text.Trim());
        }
        return result.ToString().Trim();
    }

    Report("ready", highAccuracy ? "Whisper Small · on device" : "Whisper Base · on device");
    if (Option("--test-file") is { } recordedFile)
    {
        Report("heard", await Transcribe(recordedFile));
        return;
    }
    while (await Console.In.ReadLineAsync() is { } command)
    {
        if (command != "listen") continue;
        Directory.CreateDirectory(scratch);
        var path = Path.Combine(scratch, "utterance.wav");
        try
        {
            Report("listening");
            var capture = await MicrophoneTurn.Record(path, level => Report("level", level: level));
            if (capture != CaptureResult.Speech)
            {
                Report(capture == CaptureResult.Silence ? "silence" : "unclear");
                continue;
            }
            Report("transcribing");
            var text = await Transcribe(path);
            if (text.TrimEnd('.', '!', '?').Equals("Thank you for watching", StringComparison.OrdinalIgnoreCase))
                text = "";
            Report(string.IsNullOrWhiteSpace(text) ? "unclear" : "heard", text);
        }
        finally { File.Delete(path); }
    }
}
catch (Exception error)
{
    Report("error", error.GetBaseException().Message);
    Environment.ExitCode = 1;
}
finally
{
    if (Directory.Exists(scratch)) Directory.Delete(scratch);
}
