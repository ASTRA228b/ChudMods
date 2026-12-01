namespace ChudMods.Core;

public sealed record Profile(string Name,Dictionary<string,string> Packages,Dictionary<string,string> Configs);
public sealed class Profiles(Installer installer)
{
    private string Folder=>Path.Combine(installer.Data,"profiles");
    private string FileFor(string name){if(!System.Text.RegularExpressions.Regex.IsMatch(name,"^[a-zA-Z0-9 _-]{1,48}$"))throw new InvalidDataException("Invalid profile name");return Path.Combine(Folder,name+".json");}
    public void Save(string name)
    {
        Installer.RequireGameClosed();var state=installer.State();var configs=new Dictionary<string,string>();
        foreach(var p in state.Packages.Values.Where(p=>p.Enabled))foreach(var f in p.Files.Where(f=>f.Path.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase)))
        {string path=Packages.SafePath(installer.Game,f.Path);if(File.Exists(path)&&new FileInfo(path).Length<=1024*1024)configs[f.Path]=Convert.ToBase64String(File.ReadAllBytes(path));}
        foreach(var relative in state.Configurations.Keys){string config=Packages.SafePath(installer.Game,relative);if(File.Exists(config)&&new FileInfo(config).Length<=1024*1024)configs[relative]=Convert.ToBase64String(File.ReadAllBytes(config));}
        Json.Write(FileFor(name),new Profile(name,state.Packages.Values.Where(p=>p.Enabled).ToDictionary(p=>p.Manifest.Id,p=>p.Manifest.Version),configs));
    }
    public Profile[] List()=>Directory.Exists(Folder)?Directory.GetFiles(Folder,"*.json").Select(Json.Read<Profile>).ToArray():[];
    public void Import(string file){var p=Json.Read<Profile>(file);foreach(var (id,v) in p.Packages){Packages.Id(id);SemVersion.Parse(v);}if(p.Packages.Count>128||p.Configs.Count>256)throw new InvalidDataException("Profile too large");foreach(var (path,bytes) in p.Configs){Packages.Relative(path);if(!path.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase)||Convert.FromBase64String(bytes).Length>1024*1024)throw new InvalidDataException("Invalid profile config");}Json.Write(FileFor(p.Name),p);}
    public void Export(string name,string file)=>File.Copy(FileFor(name),file,false);
    public void Apply(string name)=>installer.ApplyProfile(name=="Vanilla"?new("Vanilla",new(),new()):Json.Read<Profile>(FileFor(name)));
}
