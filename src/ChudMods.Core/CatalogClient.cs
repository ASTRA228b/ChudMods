using System.Net.Http.Json;
using System.Text.Json;

namespace ChudMods.Core;

public sealed class CatalogClient : IDisposable
{
    private readonly HttpClient http=new(new HttpClientHandler { AllowAutoRedirect=true }) {Timeout=TimeSpan.FromMinutes(5)};
    public string Origin {get;}
    public string Cache {get;}
    public bool Offline {get;private set;}
    public CatalogClient(string origin,string cache){Origin=origin.TrimEnd('/');Cache=cache;Directory.CreateDirectory(cache);http.DefaultRequestHeaders.UserAgent.ParseAdd("ChudMods/0.0.1-alpha.1");}
    public async Task<Catalog> Catalog(CancellationToken ct=default)
    {
        string file=Path.Combine(Cache,"catalog.json");
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var data=await http.GetFromJsonAsync<Catalog>(Origin+"/api/chudmods/catalog",Json.Options,timeout.Token)??throw new IOException("Empty catalog");
            if(data.Mods==null||data.Mods.Length==0)throw new InvalidDataException("Catalog has no releases");Json.Write(file,data);Offline=false;return data;
        }
        catch(Exception ex) when(ex is HttpRequestException or IOException or TaskCanceledException or JsonException)
        {
            if(ct.IsCancellationRequested)throw;Offline=true;
            if(File.Exists(file))try{var saved=Json.Read<Catalog>(file);if(saved.Mods?.Length>0)return saved;}catch(Exception e) when(e is IOException or JsonException){}
            string seed=Path.Combine(AppContext.BaseDirectory,"catalog.json");return Json.Read<Catalog>(seed);
        }
    }
    public async Task<string> Download(CatalogRelease release,IProgress<Progress>? progress=null,CancellationToken ct=default)
    {
        if(release.Status is not("official" or "reviewed"))throw new InvalidDataException("Release has not been approved");
        if(!System.Text.RegularExpressions.Regex.IsMatch(release.Sha256,"^[a-f0-9]{64}$")||release.Size is <=0 or >Packages.MaxFile)throw new InvalidDataException("Invalid release integrity metadata");
        var uri=new Uri(release.Url);if(uri.Scheme!="https")throw new InvalidDataException("Only HTTPS release downloads allowed");
        string file=Path.Combine(Cache,release.Sha256+Path.GetExtension(uri.AbsolutePath));
        if(File.Exists(file)&&Packages.HashFile(file)==release.Sha256)return file;
        string temp=file+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>Packages.MaxFile)throw new InvalidDataException("Download too large");
            await using(var input=await response.Content.ReadAsStreamAsync(ct))await using(var output=File.Create(temp))
            {
                byte[] buffer=new byte[65536];long total=0;int read;
                while((read=await input.ReadAsync(buffer,ct))>0){total+=read;if(total>release.Size||total>Packages.MaxFile)throw new InvalidDataException("Download size mismatch");await output.WriteAsync(buffer.AsMemory(0,read),ct);progress?.Report(new("download",release.Id,total,release.Size));}
                if(total!=release.Size)throw new InvalidDataException("Incomplete download");
            }
            if(Packages.HashFile(temp)!=release.Sha256)throw new InvalidDataException("Download checksum mismatch");File.Move(temp,file,true);return file;
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public async Task Install(Installer installer,Catalog catalog,Dependency[] requests,bool beta,IProgress<Progress>? progress=null,CancellationToken ct=default)
    {
        installer.UseExistingLoader();
        foreach(var (mod,release) in Resolver.Resolve(catalog,requests,beta))
        {
            ct.ThrowIfCancellationRequested();var installed=installer.State().Packages.GetValueOrDefault(mod.Id);
            if(installed?.Manifest.Version==release.Version&&installed.Enabled)continue;
            if(mod.Id=="bepinex.bepinex5"&&installed?.CacheKey==""&&installed.Enabled&&requests.All(d=>d.Id!="bepinex.bepinex5")&&catalog.Mods.SelectMany(m=>m.Releases).SelectMany(v=>v.Dependencies).Where(d=>d.Id==mod.Id).All(d=>SemVersion.Matches(installed.Manifest.Version,d.Range)))continue;
            string file=await Download(release,progress,ct);string package=file;
            if(Path.GetExtension(file).Equals(".dll",StringComparison.OrdinalIgnoreCase))
            {
                string folder=Path.Combine(Cache,"wrap-"+Guid.NewGuid());Directory.CreateDirectory(folder);
                try{string named=Path.Combine(folder,Path.GetFileName(new Uri(release.Url).AbsolutePath));File.Copy(file,named);package=Path.Combine(Cache,release.Sha256+".package.zip");if(!File.Exists(package))Packages.WrapDll(named,mod.Id,mod.Name,release.Version,package,release.Dependencies);}finally{Directory.Delete(folder,true);}
            }
            else if(mod.Id=="bepinex.bepinex5")
            {
                package=Path.Combine(Cache,release.Sha256+".package.zip");if(!File.Exists(package))LoaderPackage(file,package,release.Version);
            }
            if(mod.Id!="bepinex.bepinex5"&&Path.GetExtension(package).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            {
                using var zip=System.IO.Compression.ZipFile.OpenRead(package);
                if(!zip.Entries.Any(e=>e.FullName=="chudmods.json"))
                {
                    string converted=Path.Combine(Cache,release.Sha256+".package.zip");if(!File.Exists(converted))Packages.WrapZip(package,mod.Id,mod.Name,release.Version,converted,release.Dependencies);package=converted;
                }
            }
            var manifest=Packages.Read(package).Manifest;if(manifest.Id!=mod.Id||manifest.Version!=release.Version)throw new InvalidDataException("Catalog/package identity mismatch");
            progress?.Report(new("install",mod.Name));await Task.Run(()=>installer.Install(package),ct);
        }
    }
    private static void LoaderPackage(string zip,string output,string version)
    {
        string folder=Path.Combine(Path.GetTempPath(),"chudmods-loader-"+Guid.NewGuid());Directory.CreateDirectory(folder);
        try
        {
            using var archive=System.IO.Compression.ZipFile.OpenRead(zip);var files=new List<PackageFile>();long expanded=0;
            if(archive.Entries.Count>512)throw new InvalidDataException("Loader archive too large");
            foreach(var e in archive.Entries)
            {
                if(e.FullName.EndsWith('/'))continue;Packages.Relative(e.FullName);expanded+=e.Length;if(e.Length>Packages.MaxFile||expanded>Packages.MaxExpanded||((e.ExternalAttributes>>16)&0xF000)==0xA000)throw new InvalidDataException("Invalid loader archive");
                if(e.FullName.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||e.FullName.StartsWith(".github/"))continue;
                string name=e.FullName;bool allowed=name.StartsWith("BepInEx/core/")||name.StartsWith("BepInEx/patchers/")||name is "winhttp.dll" or "doorstop_config.ini" or ".doorstop_version";if(!allowed)continue;
                string target=Packages.SafePath(folder,name);Directory.CreateDirectory(Path.GetDirectoryName(target)!);using(var input=e.Open())using(var dest=File.Create(target))input.CopyTo(dest);files.Add(new(name,name,Packages.HashFile(target)));
            }
            if(!files.Any(f=>f.Destination=="winhttp.dll")||!files.Any(f=>f.Destination.EndsWith("BepInEx.dll")))throw new InvalidDataException("Not a Windows BepInEx 5 package");
            Json.Write(Path.Combine(folder,"chudmods.json"),new Manifest(1,"bepinex.bepinex5","BepInEx 5","BepInEx",version,"BepInEx5","stable",[],files.ToArray()));Packages.Pack(folder,output);
        }finally{Directory.Delete(folder,true);}
    }
    public void Dispose()=>http.Dispose();
}
