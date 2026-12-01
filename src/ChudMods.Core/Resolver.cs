namespace ChudMods.Core;

public static class Resolver
{
    public static IReadOnlyList<(CatalogMod Mod,CatalogRelease Release)> Resolve(Catalog catalog,Dependency[] requested,bool allowBeta)
    {
        var mods=catalog.Mods.ToDictionary(m=>m.Id,StringComparer.OrdinalIgnoreCase);
        int attempts=0;
        Dictionary<string,CatalogRelease>? Search(List<Dependency> pending,Dictionary<string,CatalogRelease> chosen)
        {
            if(++attempts>20000||chosen.Count>128||pending.Count>512)throw new InvalidDataException("Dependency graph limit");
            if(pending.Count==0)return chosen;var d=pending[0];var rest=pending.Skip(1).ToList();
            if(chosen.TryGetValue(d.Id,out var existing))return SemVersion.Matches(existing.Version,d.Range)?Search(rest,chosen):null;
            if(!mods.TryGetValue(d.Id,out var mod))return null;
            foreach(var release in mod.Releases.Where(v=>v.Status is "official" or "reviewed" && (allowBeta||v.Channel=="stable")&&SemVersion.Matches(v.Version,d.Range)).OrderByDescending(v=>SemVersion.Parse(v.Version)))
            {
                var next=new Dictionary<string,CatalogRelease>(chosen,StringComparer.OrdinalIgnoreCase){[d.Id]=release};var answer=Search(rest.Concat(release.Dependencies).ToList(),next);if(answer!=null)return answer;
            }
            return null;
        }
        var solution=Search(requested.ToList(),new(StringComparer.OrdinalIgnoreCase))??throw new InvalidDataException("Dependencies cannot be resolved with the selected channel");
        var result=new List<(CatalogMod,CatalogRelease)>();var visiting=new HashSet<string>();var visited=new HashSet<string>();
        void Visit(string id){if(visited.Contains(id))return;if(!visiting.Add(id))throw new InvalidDataException("Dependency cycle");foreach(var dep in solution[id].Dependencies)Visit(dep.Id);visiting.Remove(id);visited.Add(id);result.Add((mods[id],solution[id]));}
        foreach(string id in solution.Keys)Visit(id);return result;
    }
}
