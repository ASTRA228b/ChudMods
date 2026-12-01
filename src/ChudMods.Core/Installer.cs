using System.Diagnostics;

namespace ChudMods.Core;

public sealed class Installer
{
    public string Game {get;}
    public string Data {get;}
    public Action<int>? FaultInjection {get;set;}
    public Installer(string game)
    {
        Game=Path.GetFullPath(game);if(!File.Exists(Path.Combine(Game,"Gorilla Tag.exe")))throw new IOException("Choose a Gorilla Tag installation");
        Data=Packages.SafePath(Game,".chudmods");Directory.CreateDirectory(Data);
    }
    public static void RequireGameClosed()
    {
        if(Process.GetProcessesByName("Gorilla Tag").Length>0)throw new IOException("Close Gorilla Tag before changing installed files");
    }
    public InstallState State() => File.Exists(Path.Combine(Data,"installed.json"))?Json.Read<InstallState>(Path.Combine(Data,"installed.json")):new();
    private FileStream Lock(){RequireGameClosed();return new FileStream(Path.Combine(Data,"lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
    public sealed record Undo(string Path,bool Existed,string Backup);
    public sealed record Journal(Undo[] Files,string? PreviousState);
    private void Recover()
    {
        string path=Path.Combine(Data,"journal.json");if(!File.Exists(path))return;var journal=Json.Read<Journal>(path);
        foreach(var undo in Enumerable.Reverse(journal.Files))
        {
            string target=Packages.SafePath(Game,undo.Path);
            if(undo.Existed){string source=Packages.SafePath(Data,undo.Backup);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,true);}else if(File.Exists(target))File.Delete(target);
        }
        string state=Path.Combine(Data,"installed.json");if(journal.PreviousState==null){if(File.Exists(state))File.Delete(state);}else File.WriteAllText(state,journal.PreviousState);
        File.Delete(path);
    }
    private void Commit(Dictionary<string,byte[]?> changes,InstallState state)
    {
        string transaction="transactions/"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(Packages.SafePath(Data,transaction));
        var undo=new List<Undo>();int index=0;
        foreach(var path in changes.Keys)
        {
            string target=Packages.SafePath(Game,path);string backup=transaction+"/"+index++;bool exists=File.Exists(target);
            if(exists)File.Copy(target,Packages.SafePath(Data,backup));undo.Add(new(path,exists,backup));
        }
        string statePath=Path.Combine(Data,"installed.json");Json.Write(Path.Combine(Data,"journal.json"),new Journal(undo.ToArray(),File.Exists(statePath)?File.ReadAllText(statePath):null));
        try
        {
            index=0;
            foreach(var (path,bytes) in changes)
            {
                RequireGameClosed();string target=Packages.SafePath(Game,path);
                if(bytes==null){if(File.Exists(target))File.Delete(target);}else{Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllBytes(target,bytes);}
                FaultInjection?.Invoke(++index);
            }
            Json.Write(statePath,state);File.Delete(Path.Combine(Data,"journal.json"));
        }
        catch {Recover();throw;}
    }
    private static string Actual(InstalledPackage p,OwnedFile f)=>p.Enabled?f.Path:".chudmods/disabled/"+p.Manifest.Id+"/"+f.Path;
    private void VerifyOwned(InstalledPackage p,bool allowMissing=false)
    {
        foreach(var f in p.Files){string path=Packages.SafePath(Game,Actual(p,f));if(!File.Exists(path)){if(allowMissing)continue;throw new IOException("Managed file missing; repair first: "+f.Path);}if(Packages.HashFile(path)!=f.Sha256)throw new IOException("File modified outside ChudMods; preserve or back it up before changing: "+f.Path);}
    }
    public void UseExistingLoader()
    {
        using var lease=Lock();Recover();var state=State();if(state.Packages.ContainsKey("bepinex.bepinex5"))return;
        string file=Packages.SafePath(Game,"BepInEx/core/BepInEx.dll");if(!File.Exists(file))return;
        using var stream=File.OpenRead(file);using var pe=new System.Reflection.PortableExecutable.PEReader(stream);
        if(!pe.HasMetadata)throw new InvalidDataException("Existing loader is not managed");
        var md=System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);var assembly=md.GetAssemblyDefinition();
        if(md.GetString(assembly.Name)!="BepInEx"||assembly.Version.Major!=5)throw new InvalidDataException("Existing loader is not BepInEx 5");
        string version=assembly.Version.ToString();SemVersion.Parse(version);
        state.Packages["bepinex.bepinex5"]=new(new(1,"bepinex.bepinex5","Existing BepInEx 5 (unmanaged)","BepInEx",version,"BepInEx5","stable",[],[]),true,[],"");Commit(new(),state);
    }
    public void Install(string package,bool repair=false)
    {
        using var lease=Lock();Recover();var data=Packages.Read(package);var m=data.Manifest;var state=State();
        foreach(var d in m.Dependencies)if(!state.Packages.TryGetValue(d.Id,out var dependency)||!dependency.Enabled||!SemVersion.Matches(dependency.Manifest.Version,d.Range))throw new InvalidDataException("Install required dependency first: "+d.Id);
        state.Packages.TryGetValue(m.Id,out var old);if(old!=null)VerifyOwned(old,repair);
        foreach(var dependent in state.Packages.Values.Where(p=>p.Manifest.Id!=m.Id))foreach(var d in dependent.Manifest.Dependencies.Where(d=>d.Id==m.Id))if(!SemVersion.Matches(m.Version,d.Range))throw new InvalidDataException("Update would break "+dependent.Manifest.Name);
        foreach(var f in m.Files)
        {
            if(state.Packages.Values.Any(p=>p.Manifest.Id!=m.Id&&p.Files.Any(other=>string.Equals(other.Path,f.Destination,StringComparison.OrdinalIgnoreCase))))throw new IOException("File owned by another package");
            string target=Packages.SafePath(Game,f.Destination);
            if(File.Exists(target)&&!(old?.Enabled==true&&old.Files.Any(o=>string.Equals(o.Path,f.Destination,StringComparison.OrdinalIgnoreCase))))throw new IOException("Unmanaged file exists; no files overwritten: "+f.Destination);
        }
        string hash=Packages.HashFile(package);string cache=Packages.SafePath(Data,"cache/"+hash+".zip");Directory.CreateDirectory(Path.GetDirectoryName(cache)!);if(!File.Exists(cache))File.Copy(package,cache);
        var changes=new Dictionary<string,byte[]?>(StringComparer.OrdinalIgnoreCase);if(old!=null)foreach(var f in old.Files)changes[Actual(old,f)]=null;
        foreach(var (path,bytes) in data.Files)changes[path]=bytes;
        state.Packages[m.Id]=new(m,true,m.Files.Select(f=>new OwnedFile(f.Destination,f.Sha256)).ToArray(),hash);Commit(changes,state);
    }
    public void SetEnabled(string id,bool enabled)
    {
        using var lease=Lock();Recover();var state=State();if(!state.Packages.TryGetValue(id,out var package)||package.Enabled==enabled)return;
        if(!enabled&&state.Packages.Values.Any(p=>p.Enabled&&p.Manifest.Dependencies.Any(d=>d.Id==id)))throw new InvalidOperationException("Disable dependent packages first");
        if(enabled)foreach(var dep in package.Manifest.Dependencies)if(!state.Packages.TryGetValue(dep.Id,out var p)||!p.Enabled||!SemVersion.Matches(p.Manifest.Version,dep.Range))throw new InvalidOperationException("Enable dependencies first");
        if(id=="bepinex.bepinex5")throw new InvalidOperationException("Switch to the Vanilla profile to disable managed mods; loader files stay installed");
        VerifyOwned(package);var changes=new Dictionary<string,byte[]?>();var changed=package with{Enabled=enabled};
        foreach(var file in package.Files){string from=Actual(package,file),to=Actual(changed,file);if(File.Exists(Packages.SafePath(Game,to)))throw new IOException("Destination exists; no files overwritten");changes[to]=File.ReadAllBytes(Packages.SafePath(Game,from));changes[from]=null;}
        state.Packages[id]=changed;Commit(changes,state);
    }
    public void Remove(string id)
    {
        using var lease=Lock();Recover();var state=State();if(!state.Packages.TryGetValue(id,out var package))return;
        if(state.Packages.Values.Any(p=>p.Manifest.Id!=id&&p.Manifest.Dependencies.Any(d=>d.Id==id)))throw new InvalidOperationException("Remove dependent packages first");
        VerifyOwned(package,true);var changes=package.Files.ToDictionary(f=>Actual(package,f),_ =>(byte[]?)null);state.Packages.Remove(id);Commit(changes,state);
    }

    public void EditConfiguration(string relative,string content,string expectedHash)
    {
        using var lease=Lock();Recover();
        if(!relative.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase)||(!relative.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase)&&!relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Only game configuration files can be edited");
        string target=Packages.SafePath(Game,relative);if(!File.Exists(target)||Packages.HashFile(target)!=expectedHash)throw new IOException("Configuration changed; reopen it before saving");
        byte[] bytes=System.Text.Encoding.UTF8.GetBytes(content);if(bytes.Length>1024*1024)throw new InvalidDataException("Config exceeds 1 MiB");var state=State();state.Configurations[relative]=Packages.Hash(bytes);
        foreach(var package in state.Packages.Values.ToArray())if(package.Files.Any(f=>f.Path==relative))state.Packages[package.Manifest.Id]=package with {Files=package.Files.Select(f=>f.Path==relative?f with{Sha256=Packages.Hash(bytes)}:f).ToArray()};
        Commit(new(){{relative,bytes}},state);
    }
    public void ApplyProfile(Profile profile)
    {
        using var lease=Lock();Recover();var state=State();var changes=new Dictionary<string,byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in state.Packages.Values)VerifyOwned(p);
        var oldOwned=state.Packages.Values.SelectMany(p=>p.Files.Select(f=>Actual(p,f))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var (id,version) in profile.Packages)
        {
            Packages.Id(id);SemVersion.Parse(version);
            if(state.Packages.TryGetValue(id,out var installed)&&installed.Manifest.Version==version)continue;
            (Manifest Manifest,Dictionary<string,byte[]> Files)? cached=null;string cacheKey="";
            foreach(string file in Directory.Exists(Path.Combine(Data,"cache"))?Directory.GetFiles(Path.Combine(Data,"cache"),"*.zip"):[])
            {
                if(Packages.HashFile(file)!=Path.GetFileNameWithoutExtension(file))continue;
                var candidate=Packages.Read(file);if(candidate.Manifest.Id==id&&candidate.Manifest.Version==version){cached=candidate;cacheKey=Path.GetFileNameWithoutExtension(file);break;}
            }
            if(cached==null)throw new InvalidOperationException("Download/install the profile version before switching: "+id+" "+version);
            if(installed!=null)foreach(var file in installed.Files)changes[Actual(installed,file)]=null;
            foreach(var (path,bytes) in cached.Value.Files)
            {
                if(File.Exists(Packages.SafePath(Game,path))&&!oldOwned.Contains(path))throw new IOException("Profile cannot overwrite unmanaged files");
                if(state.Packages.Values.Any(p=>p.Manifest.Id!=id&&p.Files.Any(f=>string.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase))))throw new IOException("Profile payload owned by another package");
                changes[path]=bytes;
            }
            state.Packages[id]=new(cached.Value.Manifest,true,cached.Value.Manifest.Files.Select(f=>new OwnedFile(f.Destination,f.Sha256)).ToArray(),cacheKey);
        }
        foreach(var p in state.Packages.Values.ToArray())
        {
            if(p.Manifest.Id=="bepinex.bepinex5")continue;bool enable=profile.Packages.ContainsKey(p.Manifest.Id);if(enable==p.Enabled)continue;
            var next=p with {Enabled=enable};foreach(var f in p.Files){string from=Actual(p,f),to=Actual(next,f);if(File.Exists(Packages.SafePath(Game,to))&&!oldOwned.Contains(to))throw new IOException("Profile destination already exists");changes[to]=File.ReadAllBytes(Packages.SafePath(Game,from));changes[from]=null;}state.Packages[p.Manifest.Id]=next;
        }
        foreach(var p in state.Packages.Values.Where(p=>p.Enabled))foreach(var d in p.Manifest.Dependencies)if(!state.Packages.TryGetValue(d.Id,out var dep)||!dep.Enabled||!SemVersion.Matches(dep.Manifest.Version,d.Range))throw new InvalidOperationException("Profile dependency missing");
        foreach(var (path,value) in profile.Configs)
        {
            if(!path.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid profile config");
            var owner=state.Packages.Values.SingleOrDefault(p=>p.Enabled&&p.Files.Any(f=>f.Path==path));
            if(owner==null&&(!state.Configurations.TryGetValue(path,out var previous)||!File.Exists(Packages.SafePath(Game,path))||Packages.HashFile(Packages.SafePath(Game,path))!=previous))throw new InvalidOperationException("Profile cannot overwrite an untracked or externally modified config");
            byte[] bytes=Convert.FromBase64String(value);if(bytes.Length>1024*1024)throw new InvalidDataException("Config too large");changes[path]=bytes;state.Configurations[path]=Packages.Hash(bytes);if(owner!=null)state.Packages[owner.Manifest.Id]=owner with {Files=owner.Files.Select(f=>f.Path==path?f with{Sha256=Packages.Hash(bytes)}:f).ToArray()};
        }
        Commit(changes,state);
    }
    public string[] Audit() => State().Packages.Values.SelectMany(p=>p.Files.Where(f=>!File.Exists(Packages.SafePath(Game,Actual(p,f)))||Packages.HashFile(Packages.SafePath(Game,Actual(p,f)))!=f.Sha256).Select(f=>p.Manifest.Id+": "+f.Path)).ToArray();
    public void Repair(string id){var p=State().Packages[id];if(!p.Enabled)throw new InvalidOperationException("Enable the package first");Install(Packages.SafePath(Data,"cache/"+p.CacheKey+".zip"),true);}
    public string[] Duplicates()=>Directory.Exists(Path.Combine(Game,"BepInEx/plugins"))?Directory.EnumerateFiles(Path.Combine(Game,"BepInEx/plugins"),"*.dll",SearchOption.AllDirectories).GroupBy(Path.GetFileName,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key+": "+string.Join(", ",g)).ToArray():[];
}

