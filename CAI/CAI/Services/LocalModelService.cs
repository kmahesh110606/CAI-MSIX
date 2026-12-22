using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;

namespace CAI.Services
{
    public class LocalModelService
    {
        private InferenceSession? _session;

        // HuggingFace url placeholder (e.g. Phi-3-mini ONNX)
        private const string ModelUrl = "https://huggingface.co/microsoft/Phi-3-mini-4k-instruct-onnx/resolve/main/cpu_and_mobile/cpu-int4-rtn-block-32/phi3-mini-4k-instruct-cpu-int4-rtn-block-32.onnx";
        
        public async Task<string> DownloadModelAsync(string modelName, Action<double>? progressCallback = null)
        {
            var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var modelPath = Path.Combine(appDataPath, "CAI", "Models", modelName + ".onnx");

            if (File.Exists(modelPath))
            {
                return modelPath;
            }

            var dirPath = Path.GetDirectoryName(modelPath);
            if (!string.IsNullOrEmpty(dirPath))
            {
                Directory.CreateDirectory(dirPath);
            }

            // Basic downloader placeholder
            using var client = new HttpClient();
            using var response = await client.GetAsync(ModelUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? 1L;
            using var contentStream = await response.Content.ReadAsStreamAsync();
            using var fileStream = new FileStream(modelPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

            var buffer = new byte[8192];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead);
                totalRead += bytesRead;
                progressCallback?.Invoke((double)totalRead / totalBytes);
            }

            return modelPath;
        }

        public void LoadModel(string modelPath)
        {
            try
            {
                var options = new SessionOptions();
                // Attempt to use DirectML for NPU/GPU acceleration
                options.AppendExecutionProvider_DML(0); 
                
                _session = new InferenceSession(modelPath, options);
            }
            catch (Exception)
            {
                // Fallback to CPU if DML fails
                var options = new SessionOptions();
                _session = new InferenceSession(modelPath, options);
            }
        }

        public string Infer(string prompt)
        {
            if (_session == null) return "Model not loaded.";

            // TODO: Tokenize prompt, run session, decode output
            return "NPU Inference placeholder for: " + prompt;
        }
    }
}
