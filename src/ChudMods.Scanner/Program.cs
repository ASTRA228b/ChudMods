using ChudMods.Core;
using System.Text.Json;
try
{
 string file=args[0];if(new FileInfo(file).Length>Packages.MaxFile)throw new InvalidDataException("Size limit");
 var reports=new List<object>();
 if(Path.GetExtension(file).Equals(".dll",StringComparison.OrdinalIgnoreCase))reports.Add(Packages.InspectDll(file));
 else
 {
  string converted=Path.Combine(Path.GetTempPath(),"chudmods-inspection-"+Guid.NewGuid()+".zip");
  bool raw;using(var archive=System.IO.Compression.ZipFile.OpenRead(file))raw=!archive.Entries.Any(e=>e.FullName=="chudmods.json");
  if(raw){if(args.Length!=3)throw new InvalidDataException("Raw ZIP needs project ID and version");Packages.WrapZip(file,args[1],args[1],args[2],converted);}
  var package=Packages.Read(raw?converted:file);if(raw)File.Delete(converted);
  if(args.Length==3&&(package.Manifest.Id!=args[1]||package.Manifest.Version!=args[2]))throw new InvalidDataException("Package/project identity mismatch");if(package.Manifest.Id=="bepinex.bepinex5")throw new InvalidDataException("Community packages cannot impersonate the reserved loader");
  string temp=Path.Combine(Path.GetTempPath(),"chudmods-inspect-"+Guid.NewGuid());Directory.CreateDirectory(temp);
  try{foreach(var (path,bytes) in package.Files.Where(f=>f.Key.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))){string local=Path.Combine(temp,Guid.NewGuid()+".dll");File.WriteAllBytes(local,bytes);reports.Add(Packages.InspectDll(local));}}finally{Directory.Delete(temp,true);}
 }
 Console.WriteLine(JsonSerializer.Serialize(new {valid=true,sha256=Packages.HashFile(file),assemblies=reports,executed=false},Json.Options));return 0;
}
catch(Exception ex){Console.WriteLine(JsonSerializer.Serialize(new{valid=false,error=ex.Message,executed=false}));return 1;}
