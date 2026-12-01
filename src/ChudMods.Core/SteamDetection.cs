using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace ChudMods.Core;

public static class SteamDetection
{
    public static string[] Detect()
    {
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(OperatingSystem.IsWindows())
        {
            var key=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");if(key?.GetValue("SteamPath") is string value)roots.Add(value);key?.Dispose();
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"));
        }
        foreach(string root in roots.ToArray())
        {
            string vdf=Path.Combine(root,"steamapps","libraryfolders.vdf");if(!File.Exists(vdf))continue;
            foreach(Match m in Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s+\"([^\"]+)\""))roots.Add(m.Groups[1].Value.Replace("\\\\","\\"));
        }
        return roots.Select(r=>Path.Combine(r,"steamapps","common","Gorilla Tag")).Where(p=>File.Exists(Path.Combine(p,"Gorilla Tag.exe"))).ToArray();
    }
}
