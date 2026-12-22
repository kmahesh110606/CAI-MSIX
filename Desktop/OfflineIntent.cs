using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CaiDesktop
{
    // A nearest-example word-vector classifier for common device requests.
    // File operations require the explicit grammar so names and paths stay literal.
    internal static class OfflineIntent
    {
        static readonly Dictionary<string,string[]> Training=new Dictionary<string,string[]> {
            {"volume up",new[]{"turn the sound up","make it louder","raise the volume","increase the sound level"}},
            {"volume down",new[]{"turn the sound down","make it quieter","lower the volume","decrease the sound level"}},
            {"open sound settings",new[]{"change my audio output","choose a microphone","switch the playback device"}},
            {"open display settings",new[]{"adjust the screen resolution","change my screen brightness","configure my monitors"}},
            {"open bluetooth settings",new[]{"pair a bluetooth device","connect my bluetooth headphones","manage bluetooth devices"}},
            {"open wi-fi settings",new[]{"connect to wifi","choose a wireless network","change my wifi network"}},
            {"open terminal",new[]{"bring up a terminal","start a command line","give me a powershell window"}},
            {"open downloads",new[]{"take me to my downloads","show my downloaded files"}},
            {"open taskbar settings",new[]{"hide the widgets button","customize my taskbar","change my taskbar settings"}},
            {"mute",new[]{"silence the sound","cut the audio","shut off sound"}},
            {"open storage settings",new[]{"free up disk space","manage storage sense","check drive storage"}},
            {"open windows update settings",new[]{"check for windows updates","install latest updates","update windows system"}},
            {"open power settings",new[]{"change sleep timeout","configure power plan","manage power options"}}
        };
        static HashSet<string> Tokens(string phrase)=>new HashSet<string>(Regex.Matches(phrase.ToLowerInvariant(),@"[\p{L}\p{Nd}]+").Cast<Match>()
            .Select(m=>m.Value).Where(w=>!new[]{"a","the","my","me","it","to","please"}.Contains(w)));
        static readonly (string intent,HashSet<string> words)[] Examples=Training.SelectMany(group=>
            group.Value.Select(example=>(group.Key,Tokens(example)))).ToArray();
        public static string Interpret(string text){
            if(Regex.IsMatch(text,@"^(open|launch|start|find|search|create|delete|remove|recycle|new)\b|\b(not|never|don't|without|why|how|if|except)\b",RegexOptions.IgnoreCase))return text;
            var words=Tokens(text);if(words.Count<2)return text;
            var best=Examples.Select(ex=>new{ex.intent,score=ex.words.Intersect(words).Count()/Math.Sqrt(words.Count*ex.words.Count)})
                             .GroupBy(x=>x.intent).Select(g=>g.OrderByDescending(x=>x.score).First())
                             .OrderByDescending(x=>x.score).Take(2).ToArray();
            return best[0].score>=.78 && best[0].score-best[1].score>=.13?best[0].intent:text;
        }
    }
}
