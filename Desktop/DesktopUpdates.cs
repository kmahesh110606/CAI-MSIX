using System;
using System.Reflection;
using System.Threading.Tasks;

namespace CaiDesktop
{
    public partial class Desk
    {
        static readonly Version DesktopVersion = Version.Parse(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
        bool checkingDesktopUpdates;

        async Task CheckForDesktopUpdates()
        {
            if (checkingDesktopUpdates) return;
            checkingDesktopUpdates = true;
            try
            {
                var release = await HostedService.Request("/api/releases/windows/latest/");
                if (!Version.TryParse((string)release["version"], out var version))
                    throw new InvalidOperationException("The website returned an invalid release version.");
                if (version <= DesktopVersion)
                    CaiDialog.Notify(this, "Desktop updates", $"CAI Desktop {DesktopVersion} is up to date.");
                else if (CaiDialog.Confirm(this, "Desktop update available", $"CAI Desktop {version} is available on the CAI website.",
                    "Open downloads", "OpenInNew"))
                    Device.Launch(HostedService.Url("/releases/"));
            }
            catch (Exception ex) { CaiDialog.Notify(this, "Desktop updates", ex.GetBaseException().Message, error: true); }
            finally { checkingDesktopUpdates = false; }
        }
    }
}
