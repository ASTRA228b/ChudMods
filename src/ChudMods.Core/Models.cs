using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChudMods.Core;

public sealed record Dependency(string Id, string Range);
public sealed record PackageFile(string Source, string Destination, string Sha256);
public sealed record Manifest(int SchemaVersion, string Id, string Name, string Author, string Version, string Loader, string Channel, Dependency[] Dependencies, PackageFile[] Files);
public sealed record CatalogRelease(string Id, string Version, string Channel, string Url, string Sha256, long Size, string Status, string? PublishedAt, string Changelog, Dependency[] Dependencies, string[]? GameVersions = null)
{
    public override string ToString() => Version;
}
public sealed record CatalogMod(string Id, string Slug, string Name, string Summary, string Description, string Author, bool Official, string Category, string Repository, string License, CatalogRelease[] Releases, string[]? Tags = null);
public sealed record Catalog(CatalogMod[] Mods, string? SyncedAt);
public sealed record OwnedFile(string Path, string Sha256);
public sealed record InstalledPackage(Manifest Manifest, bool Enabled, OwnedFile[] Files, string CacheKey);
public sealed class InstallState { public int SchemaVersion {get;set;} = 1; public Dictionary<string, InstalledPackage> Packages {get;set;} = new(StringComparer.OrdinalIgnoreCase); public Dictionary<string,string> Configurations {get;set;} = new(StringComparer.OrdinalIgnoreCase); }
public sealed record Progress(string Phase, string Message, long Done = 0, long Total = 0);
public static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true, MaxDepth = 32 };
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Invalid JSON");
    public static void Write<T>(string path, T value) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); string temp = path + ".tmp"; File.WriteAllText(temp, JsonSerializer.Serialize(value, Options)); File.Move(temp, path, true); }
}
public sealed record SemVersion(int Major, int Minor, int Patch, string Pre = "", int Revision = 0) : IComparable<SemVersion>
{
    public static SemVersion Parse(string input)
    {
        var m = Regex.Match(input, @"^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:\.(0|[1-9]\d*))?(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (!m.Success) throw new InvalidDataException("Invalid semantic version: " + input);
        return new(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), m.Groups[5].Value, m.Groups[4].Success?int.Parse(m.Groups[4].Value):0);
    }
    public int CompareTo(SemVersion? b)
    {
        if (b == null) return 1;
        int c = Major.CompareTo(b.Major); if(c!=0)return c; c=Minor.CompareTo(b.Minor);if(c!=0)return c;c=Patch.CompareTo(b.Patch);if(c!=0)return c;c=Revision.CompareTo(b.Revision);if(c!=0)return c;
        if(Pre.Length==0)return b.Pre.Length==0?0:1;if(b.Pre.Length==0)return -1;
        var aParts=Pre.Split('.');var bParts=b.Pre.Split('.');
        for(int i=0;i<Math.Min(aParts.Length,bParts.Length);i++) { bool an=long.TryParse(aParts[i],out long av),bn=long.TryParse(bParts[i],out long bv);c=an&&bn?av.CompareTo(bv):an?-1:bn?1:string.CompareOrdinal(aParts[i],bParts[i]);if(c!=0)return c; }
        return aParts.Length.CompareTo(bParts.Length);
    }
    public static bool Matches(string version, string range)
    {
        var v=Parse(version); if(range=="*")return true;
        foreach(string term in range.Split(' ',StringSplitOptions.RemoveEmptyEntries))
        {
            string op=term.StartsWith(">=")||term.StartsWith("<=")?term[..2]:term.StartsWith('^')||term.StartsWith('>')||term.StartsWith('<')||term.StartsWith('=')?term[..1]:"=";
            var target=Parse(op=="="&&!term.StartsWith('=')?term:term[op.Length..]);int c=v.CompareTo(target);
            bool okay=op switch { ">="=>c>=0,"<="=>c<=0,">"=>c>0,"<"=>c<0,"^"=>c>=0&&v.CompareTo(target.Major>0?new(target.Major+1,0,0):target.Minor>0?new(0,target.Minor+1,0):new(0,0,target.Patch+1))<0,_=>c==0 };
            if(!okay)return false;
        }
        return range.Length>0;
    }
}
