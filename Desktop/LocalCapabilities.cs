using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Media.Control;
using Forms=System.Windows.Forms;

namespace CaiDesktop {
    public partial class Desk {
        async Task<string> LocalCapability(string query){
            string input=query.Trim().ToLowerInvariant();
            if((Regex.IsMatch(input,@"\b(battery|charge|power)\b") &&
               Regex.IsMatch(input,@"\b(how|what|check|remaining|level|left|status|percentage|percent|life|state|source|plugged|charging|ac)\b")) ||
               Regex.IsMatch(input,@"^(?:check\s+)?(?:battery|power)(?:\s+(?:status|level|info|life|percentage|state))?$")){
                var power=Forms.SystemInformation.PowerStatus;
                float fraction=power.BatteryLifePercent;
                string chargeStatus=power.BatteryChargeStatus.ToString();
                return fraction<0||fraction>1?$"Power source: {power.PowerLineStatus} ({chargeStatus}).":$"Battery is at {fraction:P0} ({chargeStatus}). Power source: {power.PowerLineStatus}.";
            }
            if(Regex.IsMatch(input,@"^(?:(?:what(?:'s| is)|tell me|show me) (?:the |today's )?)?(?:current |local )?(?:time|date)(?: today| is it)?$"))
                return DateTimeOffset.Now.ToString("dddd, d MMMM yyyy · h:mm tt");
            if(Regex.IsMatch(input,@"\b(ram|memory)\b") && Regex.IsMatch(input,@"\b(available|free|left|how much|system|status|usage|check)\b")){
                var pc=new Microsoft.VisualBasic.Devices.ComputerInfo();
                double avail=pc.AvailablePhysicalMemory/1073741824d;
                double total=pc.TotalPhysicalMemory/1073741824d;
                string profile=total<=8.5?" · 8GB memory optimization active":"";
                return $"{avail:F1} GB available of {total:F1} GB installed{profile}.";
            }
            if(!Regex.IsMatch(input,@"^(?:(?:play|pause|resume|skip|next|previous)(?: (?:the|my|this|to))* (?:song|music|media|track|playback)|(?:next|previous) track)$"))return null;
            RequireControls();
            var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session=manager.GetCurrentSession();if(session==null)return "No app is publishing a Windows media session.";
            string action=input.Split(' ').First();
            bool applied=action=="pause"?await session.TryPauseAsync():action=="skip"||action=="next"?await session.TrySkipNextAsync():action=="previous"?await session.TrySkipPreviousAsync():await session.TryPlayAsync();
            return applied?"Updated playback in "+session.SourceAppUserModelId+".":"The current media app did not accept that command.";
        }
    }
}
