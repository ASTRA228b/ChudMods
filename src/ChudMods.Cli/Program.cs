using System.Net.Http.Json;
using ChudMods.Core;
using System.Text.Json;

try
{
    string origin=Environment.GetEnvironmentVariable("CHUDMODS_API")??"https://chudgpt-landing.vercel.app";
    using var client=new CatalogClient(origin,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChudMods","cache"));
    string command=args.FirstOrDefault()??"help";
    string At(int index)=>args.Length>index?args[index]:throw new ArgumentException("Missing argument");
    string Game()=>Environment.GetEnvironmentVariable("CHUDMODS_GAME")??SteamDetection.Detect().FirstOrDefault()??throw new IOException("Set CHUDMODS_GAME to your game directory");
    switch(command)
    {
        case "init":
            string folder=At(1);Directory.CreateDirectory(Path.Combine(folder,"plugins"));Json.Write(Path.Combine(folder,"chudmods.json"),new Manifest(1,"yourname.yourmod","Your mod","Your name","0.0.1","BepInEx5","experimental",[new("bepinex.bepinex5",">=5.4.23")],[]));Console.WriteLine("Copy payloads to plugins/, add file source/destination/SHA-256 entries, then pack.");break;
        case "pack": Packages.Pack(At(1),At(2));Console.WriteLine(Packages.HashFile(At(2)));break;
        case "validate":Console.WriteLine(JsonSerializer.Serialize(Packages.Read(At(1)).Manifest,Json.Options));break;
        case "inspect":Console.WriteLine(JsonSerializer.Serialize(Packages.InspectDll(At(1)),Json.Options));break;
        case "import-zip":Packages.WrapZip(At(1),At(2),At(3),At(4),At(5));break;
        case "wrap":Packages.WrapDll(At(1),At(2),At(3),At(4),At(5));break;
        case "search":var catalog=await client.Catalog();foreach(var m in catalog.Mods.Where(m=>(m.Name+" "+m.Summary).Contains(args.ElementAtOrDefault(1)??"",StringComparison.OrdinalIgnoreCase)))Console.WriteLine(m.Id+"  "+m.Name+"  "+m.Releases.FirstOrDefault()?.Version);break;
        case "install":
            var manager=new Installer(Game());if(File.Exists(At(1)))manager.Install(At(1));else await client.Install(manager,await client.Catalog(),[new(At(1),args.ElementAtOrDefault(2) is string range && !range.StartsWith("--")?range:"*")],args.Contains("--beta"),new Progress<ChudMods.Core.Progress>(p=>Console.WriteLine($"{p.Phase}: {p.Message} {p.Done}/{p.Total}")));break;
        case "update":var engine=new Installer(Game());await client.Install(engine,await client.Catalog(),engine.State().Packages.Keys.Select(id=>new Dependency(id,"*")).ToArray(),args.Contains("--beta"));break;
        case "enable":new Installer(Game()).SetEnabled(At(1),true);break;
        case "disable":new Installer(Game()).SetEnabled(At(1),false);break;
        case "remove":new Installer(Game()).Remove(At(1));break;
        case "repair":new Installer(Game()).Repair(At(1));break;
        case "audit":Console.WriteLine(string.Join('\n',new Installer(Game()).Audit()));break;
        case "detect":Console.WriteLine(string.Join('\n',SteamDetection.Detect()));break;
        case "profile":var profiles=new Profiles(new Installer(Game()));switch(At(1)){case "save":profiles.Save(At(2));break;case "apply":profiles.Apply(At(2));break;case "import":profiles.Import(At(2));break;case "export":profiles.Export(At(2),At(3));break;default:foreach(var p in profiles.List())Console.WriteLine(p.Name);break;}break;
        case "publish":
            var manifest=Packages.Read(At(1)).Manifest;
            string token=Environment.GetEnvironmentVariable("CHUDMODS_PUBLISH_TOKEN")??throw new InvalidOperationException("Set CHUDMODS_PUBLISH_TOKEN to an account access token; never put it in arguments");
            using(var http=new HttpClient())
            {
                http.DefaultRequestHeaders.Authorization=new("Bearer",token);var bytes=await File.ReadAllBytesAsync(At(1));
                var begin=await http.PostAsJsonAsync(origin+"/api/chudmods/uploads",new {action="begin",projectId=At(2),version=At(3),channel=args.ElementAtOrDefault(4)??"experimental",extension="zip",size=bytes.Length},Json.Options);begin.EnsureSuccessStatusCode();
                var info=await begin.Content.ReadFromJsonAsync<JsonElement>(Json.Options);
                string? base64=null;
                if(info.TryGetProperty("local",out var local)&&local.GetBoolean())base64=Convert.ToBase64String(bytes);
                else
                {
                    using var storage=new HttpClient();using var content=new ByteArrayContent(bytes);content.Headers.ContentType=new("application/zip");var upload=await storage.PutAsync(info.GetProperty("signedUrl").GetString(),content);upload.EnsureSuccessStatusCode();
                }
                var complete=await http.PostAsJsonAsync(origin+"/api/chudmods/uploads",new {action="complete",projectId=At(2),id=info.GetProperty("id").GetString(),base64,changelog="Submitted using ChudMods CLI",dependencies=manifest.Dependencies,gameVersions=Array.Empty<string>()},Json.Options);Console.WriteLine(await complete.Content.ReadAsStringAsync());complete.EnsureSuccessStatusCode();
            }
            break;
        default:Console.WriteLine("chudmods init <dir> | pack <dir> <zip> | validate <zip> | inspect <dll> | wrap <dll> <id> <name> <version> <zip> | search [text] | install <id|zip> [range] [--beta] | update [--beta] | enable/disable/remove/repair <id> | audit | detect | profile save/apply/import/export/list | publish <zip> <projectId> <version> [channel]");break;
    }
    return 0;
}
catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
