using ChudMods.Core;
using System.IO.Compression;

int checks=0;void Check(bool v,string name){if(!v)throw new Exception(name);checks++;}
void Throws(Action a,string name){try{a();}catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException){checks++;return;}throw new Exception(name);}
string root=Path.Combine(Path.GetTempPath(),"chudmods-tests-"+Guid.NewGuid());Directory.CreateDirectory(root);
string Package(string id,string version,string content,Dependency[]? deps=null)
{
    string dir=Path.Combine(root,Guid.NewGuid().ToString());Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"payload.dll"),content);var manifest=new Manifest(1,id,id,"tests",version,"BepInEx5","stable",deps??[],[new("payload.dll","BepInEx/plugins/"+id+".dll",Packages.HashFile(Path.Combine(dir,"payload.dll")))]);Json.Write(Path.Combine(dir,"chudmods.json"),manifest);string zip=dir+".zip";Packages.Pack(dir,zip);return zip;
}
try
{
    foreach(string path in new[]{"../evil.dll","/evil","C:/evil","BepInEx/plugins/CON.dll","BepInEx/plugins/a.dll:evil","BepInEx\\plugins\\x","BepInEx/plugins/a. "})Throws(()=>Packages.Relative(path),"Traversal accepted: "+path);
    Check(SemVersion.Matches("1.2.3","^1.0.0")&&!SemVersion.Matches("2.0.0","^1.0.0")&&SemVersion.Parse("1.0.0-beta.10").CompareTo(SemVersion.Parse("1.0.0-beta.2"))>0,"Semver ranges and prerelease ordering");
    string game=Path.Combine(root,"Game");Directory.CreateDirectory(game);File.WriteAllText(Path.Combine(game,"Gorilla Tag.exe"),"fixture");var engine=new Installer(game);
    string first=Package("test.one","1.0.0","first");engine.Install(first);Check(engine.Audit().Length==0,"Clean install");
    engine.SetEnabled("test.one",false);Check(!File.Exists(Path.Combine(game,"BepInEx/plugins/test.one.dll")),"Disabled file removed from loader");engine.SetEnabled("test.one",true);Check(File.ReadAllText(Path.Combine(game,"BepInEx/plugins/test.one.dll"))=="first","Reenable restores payload");
    string second=Package("test.one","2.0.0","second");engine.FaultInjection=_=>throw new IOException("injected disk error");Throws(()=>engine.Install(second),"Fault injection");engine.FaultInjection=null;Check(File.ReadAllText(Path.Combine(game,"BepInEx/plugins/test.one.dll"))=="first"&&engine.State().Packages["test.one"].Manifest.Version=="1.0.0","Rollback restores files and manifest");
    engine.Install(second);engine.Install(first);Check(engine.State().Packages["test.one"].Manifest.Version=="1.0.0","Version rollback");
    var versions=new Profiles(engine);versions.Save("OldVersion");engine.Install(second);versions.Apply("OldVersion");Check(engine.State().Packages["test.one"].Manifest.Version=="1.0.0","Profiles restore cached package versions atomically");
    Directory.CreateDirectory(Path.Combine(game,"BepInEx/config"));string config=Path.Combine(game,"BepInEx/config/test.cfg");File.WriteAllText(config,"a=1");
    engine.EditConfiguration("BepInEx/config/test.cfg","a=2",Packages.HashFile(config));versions.Save("Config");engine.EditConfiguration("BepInEx/config/test.cfg","a=3",Packages.HashFile(config));versions.Apply("Config");Check(File.ReadAllText(config)=="a=2","Profile restores explicitly tracked config");
    string dependent=Package("test.two","1.0.0","dependency",[new("test.one","^1.0.0")]);engine.Install(dependent);Throws(()=>engine.Remove("test.one"),"Dependency protection");Throws(()=>engine.Install(second),"Update dependency protection");
    var profiles=new Profiles(engine);profiles.Save("Working");profiles.Apply("Vanilla");Check(engine.State().Packages.Values.All(p=>!p.Enabled),"Vanilla disables managed mods");profiles.Apply("Working");Check(engine.State().Packages.Values.All(p=>p.Enabled),"Profile restore");
    engine.Remove("test.two");File.WriteAllText(Path.Combine(game,"BepInEx/plugins/unrelated.dll"),"keep");File.WriteAllText(Path.Combine(game,"BepInEx/plugins/test.one.dll"),"external edit");Throws(()=>engine.Remove("test.one"),"Modified file protection");Check(File.Exists(Path.Combine(game,"BepInEx/plugins/unrelated.dll")),"Unrelated file preserved");
    string malformed=Path.Combine(root,"bad.zip");using(var zip=ZipFile.Open(malformed,ZipArchiveMode.Create)){using var writer=new StreamWriter(zip.CreateEntry("../oops.dll").Open());writer.Write("bad");}Throws(()=>Packages.Read(malformed),"Archive traversal protection");
    var releases=new[]{new CatalogRelease("r","1.0.0","stable","https://example.com/a",new string('a',64),1,"reviewed",null,"",[]),new CatalogRelease("b","2.0.0-beta.1","beta","https://example.com/b",new string('b',64),1,"reviewed",null,"",[])};
    var catalog=new Catalog([new("test.one","one","One","","","author",false,"utilities","","unknown",releases)],null);
    Check(Resolver.Resolve(catalog,[new("test.one","*")],false)[0].Release.Version=="1.0.0","Stable channel excludes beta");Check(Resolver.Resolve(catalog,[new("test.one","*")],true)[0].Release.Version=="2.0.0-beta.1","Beta opt-in");Throws(()=>Resolver.Resolve(catalog,[new("missing.mod","*")],false),"Missing dependency");
    if(args.Contains("--network"))
    {
        string game2=Path.Combine(root,"NetworkGame");Directory.CreateDirectory(game2);File.WriteAllText(Path.Combine(game2,"Gorilla Tag.exe"),"fixture");var networkEngine=new Installer(game2);
        using var client=new CatalogClient("https://chudgpt-landing.vercel.app",Path.Combine(root,"network-cache"));var official=Json.Read<Catalog>(Path.GetFullPath("catalog/official.json"));
        await client.Install(networkEngine,official,[new("chudai.chudpad","=0.0.2-beta.1")],true);
        Check(networkEngine.Audit().Length==0&&networkEngine.State().Packages.ContainsKey("bepinex.bepinex5")&&networkEngine.State().Packages.ContainsKey("chudai.chudpad"),"Official GitHub checksum download, loader dependency, wrapping and fixture installation");
        networkEngine.SetEnabled("chudai.chudpad",false);networkEngine.SetEnabled("chudai.chudpad",true);Check(networkEngine.Audit().Length==0,"Real package fixture enable/disable integrity");
    }
    Console.WriteLine($"PASS {checks} installer, rollback, path, profile and dependency checks. No real game files changed.");
}
finally{Directory.Delete(root,true);}
