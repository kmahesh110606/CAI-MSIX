using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Cai.WidgetDock;

public partial class App : Application
{
    [STAThread]
    static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dock = new DockWindow();
        _ = Task.Run(()=>ReadState(dock));
    }

    static async Task ReadState(DockWindow dock)
    {
        try
        {
            while (await Console.In.ReadLineAsync() is { } line)
            {
                var permissions = System.Text.Json.JsonSerializer.Deserialize<DockPermissions>(line);
                if (permissions != null) dock.DispatcherQueue.TryEnqueue(()=>dock.SetPermissions(permissions));
            }
        }
        catch (IOException) { }
        finally { dock.DispatcherQueue.TryEnqueue(dock.ShutDown); }
    }
}

internal sealed record DockPermissions(bool Search, bool Controls, bool Documents, bool Voice,
    bool ShowStrip = true, bool SearchActive = false, bool ChatActive = false, bool VoiceActive = false, int OpenShelf = 0, int VoiceLevel = 0, bool Light = false);
