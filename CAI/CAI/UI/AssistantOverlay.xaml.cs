using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CAI.UI
{
    public sealed partial class AssistantOverlay : Page
    {
        private string _transcription = string.Empty;

        public AssistantOverlay()
        {
            InitializeComponent();
            
            this.Loaded += (s, e) =>
            {
                WaveformAnimation.Begin();
            };

            // Subscribe to speech events
            App.Speech.OnTranscription += (s, text) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    _transcription = text;
                    TranscriptionText.Text = text;
                    
                    // Auto-execute if finished
                    if (!string.IsNullOrEmpty(text) && text.EndsWith("."))
                    {
                        _ = ExecuteCommandAsync(text);
                    }
                });
            };
        }

        private async System.Threading.Tasks.Task ExecuteCommandAsync(string text)
        {
            var (success, result) = await App.TaskExecutor.ExecuteAsync(text, "system");
            TranscriptionText.Text = success ? "Done." : "Failed.";
            
            await System.Threading.Tasks.Task.Delay(1500);
            Cancel_Click(this, new RoutedEventArgs());
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _ = App.Speech.StopListeningAsync();
            App.CurrentVoiceWindow?.Close();
            App.CurrentVoiceWindow = null;
        }

        private void Logo_Click(object sender, RoutedEventArgs e)
        {
            App.NavigateToMainWindow();
            Cancel_Click(sender, e);
        }
    }
}
