using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChudMods.Core;

public static class Packages
{
    public const long MaxFile = 64 * 1024 * 1024, MaxExpanded = 256 * 1024 * 1024;
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string HashFile(string path) { using var stream=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(stream)); }
    public static void Id(string id) { if(!Regex.IsMatch(id,@"^[a-z0-9][a-z0-9.-]{2,79}$",RegexOptions.CultureInvariant))throw new InvalidDataException("Invalid package ID"); }
    public static string Relative(string path)
    {
        if(string.IsNullOrWhiteSpace(path)||path.Length>240||path.Contains('\\')||path.StartsWith('/')||path.Contains(':')||path.Any(char.IsControl))throw new InvalidDataException("Unsafe path");
        foreach(var part in path.Split('/'))if(part.Length==0||part is "." or ".."||part.EndsWith('.')||part.EndsWith(' ')||Regex.IsMatch(part.Split('.')[0],@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))throw new InvalidDataException("Unsafe path component");
        return path;
    }
    public static string SafePath(string root,string path)
    {
        Relative(path); root=Path.GetFullPath(root);string result=Path.GetFullPath(Path.Combine(root,path.Replace('/',Path.DirectorySeparatorChar)));
        if(!result.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Path escaped root");
        for(string? current=result;current!=null;current=Path.GetDirectoryName(current))
        {
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("Symbolic links/reparse points are not install targets");
            if(string.Equals(current,root,StringComparison.OrdinalIgnoreCase))break;
        }
        return result;
    }
    public static void Validate(Manifest m)
    {
        if(m.SchemaVersion!=1||m.Name.Length is <1 or >100||m.Author.Length is <1 or >100||m.Loader!="BepInEx5"||m.Channel is not ("stable" or "beta" or "experimental"))throw new InvalidDataException("Unsupported manifest");
        Id(m.Id);SemVersion.Parse(m.Version);if(m.Files.Length is <1 or >256||m.Dependencies.Length>32)throw new InvalidDataException("Package limits exceeded");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var sources=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in m.Files)
        {
            Relative(f.Source);Relative(f.Destination);
            bool loader=m.Id=="bepinex.bepinex5";
            bool approved=f.Destination.StartsWith("BepInEx/plugins/",StringComparison.OrdinalIgnoreCase)||f.Destination.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase);
            if(loader)approved=f.Destination.StartsWith("BepInEx/core/",StringComparison.OrdinalIgnoreCase)||f.Destination.StartsWith("BepInEx/patchers/",StringComparison.OrdinalIgnoreCase)||f.Destination is "winhttp.dll" or "doorstop_config.ini" or ".doorstop_version"||approved;
            if(!approved||!seen.Add(f.Destination)||!sources.Add(f.Source)||!Regex.IsMatch(f.Sha256,"^[a-f0-9]{64}$"))throw new InvalidDataException("Invalid or duplicate destination/hash");
            if(!loader && (f.Destination.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase)&&!f.Destination.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase)&&!f.Destination.EndsWith(".json",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Only cfg/json configuration payloads allowed");
        }
        foreach(var d in m.Dependencies){Id(d.Id);if(d.Id==m.Id||d.Range.Length>100)throw new InvalidDataException("Invalid dependency");SemVersion.Matches("0.0.0",d.Range);}
    }
    public static (Manifest Manifest,Dictionary<string,byte[]> Files) Read(string path)
    {
        if(new FileInfo(path).Length>MaxFile)throw new InvalidDataException("Package exceeds 64 MiB");
        using var archive=ZipFile.OpenRead(path);if(archive.Entries.Count>512)throw new InvalidDataException("Too many archive entries");
        var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);long expanded=0;
        foreach(var e in archive.Entries)
        {
            if(e.FullName.EndsWith('/')){Relative(e.FullName.TrimEnd('/'));continue;}
            Relative(e.FullName);expanded=checked(expanded+e.Length);
            if(e.Length>MaxFile||expanded>MaxExpanded||e.Length>Math.Max(1024*1024,e.CompressedLength*200)||((e.ExternalAttributes>>16)&0xF000)==0xA000||!entries.TryAdd(e.FullName,e))throw new InvalidDataException("Archive limits, link or duplicate entry");
        }
        if(!entries.TryGetValue("chudmods.json",out var manifestEntry)||manifestEntry.Length>131072)throw new InvalidDataException("Missing or oversized chudmods.json");
        using var reader=manifestEntry.Open();var m=JsonSerializer.Deserialize<Manifest>(reader,Json.Options)??throw new InvalidDataException("Invalid manifest");Validate(m);
        if(entries.Count!=m.Files.Length+1)throw new InvalidDataException("Unlisted archive files");
        var payload=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in m.Files)
        {
            if(!entries.TryGetValue(f.Source,out var e))throw new InvalidDataException("Missing payload");using var input=e.Open();using var output=new MemoryStream();input.CopyTo(output);var bytes=output.ToArray();
            if(Hash(bytes)!=f.Sha256)throw new InvalidDataException("Payload hash mismatch");payload.Add(f.Destination,bytes);
        }
        return(m,payload);
    }
    public static void Pack(string folder,string output)
    {
        var m=Json.Read<Manifest>(Path.Combine(folder,"chudmods.json"));Validate(m);Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using(var archive=ZipFile.Open(output,ZipArchiveMode.Create))
        {
            using(var stream=archive.CreateEntry("chudmods.json").Open())JsonSerializer.Serialize(stream,m,Json.Options);
            foreach(var f in m.Files){string path=SafePath(folder,f.Source);if(HashFile(path)!=f.Sha256)throw new InvalidDataException("Pack input hash mismatch");archive.CreateEntryFromFile(path,f.Source,CompressionLevel.Optimal);}
        }
        Read(output);
    }
    public static object InspectDll(string path)
    {
        using var stream=File.OpenRead(path);using var pe=new PEReader(stream);
        if(!pe.HasMetadata)throw new InvalidDataException("Not a managed DLL");var md=pe.GetMetadataReader();var a=md.GetAssemblyDefinition();
        return new {Name=md.GetString(a.Name),Version=a.Version.ToString(),References=md.AssemblyReferences.Select(h=>md.GetString(md.GetAssemblyReference(h).Name)).ToArray(),PInvokeMethods=md.MethodDefinitions.Count(h=>(md.GetMethodDefinition(h).Attributes&System.Reflection.MethodAttributes.PinvokeImpl)!=0),Executed=false};
    }
    public static Manifest WrapZip(string zip,string id,string name,string version,string output,Dependency[]? dependencies=null)
    {
        Id(id);SemVersion.Parse(version);if(id=="bepinex.bepinex5")throw new InvalidDataException("Use the official loader importer");
        string folder=Path.Combine(Path.GetTempPath(),"chudmods-import-"+Guid.NewGuid());Directory.CreateDirectory(folder);
        try
        {
            using var archive=ZipFile.OpenRead(zip);if(new FileInfo(zip).Length>MaxFile||archive.Entries.Count>512)throw new InvalidDataException("ZIP limits exceeded");
            var files=new List<PackageFile>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
            foreach(var e in archive.Entries)
            {
                if(e.FullName.EndsWith('/')){Relative(e.FullName.TrimEnd('/'));continue;}Relative(e.FullName);total+=e.Length;
                if(e.Length>MaxFile||total>MaxExpanded||e.Length>Math.Max(1048576,e.CompressedLength*200)||((e.ExternalAttributes>>16)&0xf000)==0xa000)throw new InvalidDataException("Unsafe ZIP entry");
                string extension=Path.GetExtension(e.FullName).ToLowerInvariant();if(extension is ".txt" or ".md"||e.FullName.StartsWith("__MACOSX/"))continue;
                if(extension is not(".dll" or ".json" or ".cfg" or ".png" or ".wav" or ".ogg" or ".assetbundle"))throw new InvalidDataException("Unsupported ZIP payload; create an explicit manifest");
                string destination=e.FullName.StartsWith("BepInEx/",StringComparison.OrdinalIgnoreCase)?e.FullName:e.FullName.StartsWith("plugins/",StringComparison.OrdinalIgnoreCase)||e.FullName.StartsWith("config/",StringComparison.OrdinalIgnoreCase)?"BepInEx/"+e.FullName:"BepInEx/plugins/"+e.FullName;
                if(!seen.Add(destination))throw new InvalidDataException("Duplicate ZIP destination");string source="payload/"+files.Count;string path=SafePath(folder,source);Directory.CreateDirectory(Path.GetDirectoryName(path)!);using(var input=e.Open())using(var outputStream=File.Create(path))input.CopyTo(outputStream);files.Add(new(source,destination,HashFile(path)));
            }
            var manifest=new Manifest(1,id,name,"Local import",version,"BepInEx5",SemVersion.Parse(version).Pre.Length>0?"beta":"stable",dependencies??[new("bepinex.bepinex5",">=5.4.23")],files.ToArray());Json.Write(Path.Combine(folder,"chudmods.json"),manifest);Pack(folder,output);return manifest;
        }
        finally{Directory.Delete(folder,true);}
    }
    public static Manifest WrapDll(string dll,string id,string name,string version,string output,Dependency[]? dependencies=null)
    {
        InspectDll(dll);var folder=Path.Combine(Path.GetTempPath(),"chudmods-pack-"+Guid.NewGuid());Directory.CreateDirectory(Path.Combine(folder,"plugins"));
        try {string file=Path.GetFileName(dll);File.Copy(dll,Path.Combine(folder,"plugins",file));var m=new Manifest(1,id,name,"Local import",version,"BepInEx5",SemVersion.Parse(version).Pre.Length>0?"beta":"stable",dependencies??[new("bepinex.bepinex5",">=5.4.23")],[new("plugins/"+file,"BepInEx/plugins/"+file,HashFile(dll))]);Json.Write(Path.Combine(folder,"chudmods.json"),m);Pack(folder,output);return m;}finally{Directory.Delete(folder,true);}
    }
}
