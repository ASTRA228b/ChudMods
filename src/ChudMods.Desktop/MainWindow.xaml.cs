using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ChudMods.Core;

namespace ChudMods.Desktop;

public partial class MainWindow : Window
{
    public sealed class Item : INotifyPropertyChanged
    {
        public CatalogMod Mod {get;}
        public string Installed {get;}
        public string Name=>Mod.Name;
        public override string ToString()=>Name;
        public string Summary=>Mod.Summary;
        public string Badge=>Mod.Official?"ChudAI · "+Mod.Author:Mod.Id=="bepinex.bepinex5"?"BepInEx upstream":Mod.Author;
        public string SelectionName=>"Select "+Name;
        private string available;
        public string Available {get=>available;set{available=value;PropertyChanged?.Invoke(this,new(nameof(Available)));}}
        public bool CanInstall {get;}
        private bool chosen;
        private readonly Action<Item> changed;
        public bool IsChecked {get=>chosen;set{if(chosen==value)return;chosen=value;PropertyChanged?.Invoke(this,new(nameof(IsChecked)));changed(this);}}
        public event PropertyChangedEventHandler? PropertyChanged;
        public Item(CatalogMod mod,string installed,string version,bool selected,bool canInstall,Action<Item> onChanged)
        {Mod=mod;Installed=installed;available=version;chosen=selected;CanInstall=canInstall;changed=onChanged;}
    }
    public sealed class Preferences
    {
        public string Game {get;set;}="";
        public string Theme {get;set;}="dark";
        public string Accent {get;set;}="#C2FB37";
    }
    private readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChudMods","settings.json");
    private readonly CatalogClient client;
    private Catalog catalog=new([],null);
    private Preferences preferences=new();
    private Installer? installer;
    private bool installedOnly;
    private sealed record InstallBatch(Installer Target,Catalog Catalog,Dependency[] Requests,bool Beta,string Label);
    private readonly Queue<InstallBatch> queue=new();
    private readonly HashSet<string> chosenMods=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> chosenVersions=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> existingFiles=new(StringComparer.OrdinalIgnoreCase);
    private InstallState installedState=new();
    private bool rebuilding;
    private bool processing;
    private CancellationTokenSource cancellation=new();
    public MainWindow()
    {
        InitializeComponent();
        client=new(Environment.GetEnvironmentVariable("CHUDMODS_API")??"https://chudgpt-landing.vercel.app",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChudMods","cache"));
        if(File.Exists(config))try{preferences=Json.Read<Preferences>(config);}catch(IOException){}catch(System.Text.Json.JsonException){}
        GamePath.Text=preferences.Game;Theme(preferences.Theme=="light");SetAccent(preferences.Accent);
        Loaded+=async(_,_)=>await Run(async()=>{await Refresh();if(preferences.Game.Length>0)UseGame();else Detect();HandleProtocol();});
        Closed+=(_,_)=>{cancellation.Cancel();client.Dispose();};
    }
    private void Save()=>Json.Write(config,preferences);
    private async Task Run(Func<Task> task)
    {
        try{await task();}
        catch(OperationCanceledException){Status.Text="Download cancelled.";}
        catch(Exception ex){Status.Text=ex.Message;}
    }
    private Task Local(Action task)=>Run(async()=>{await Task.Run(task);Status.Text="Done.";ReadInstalled();ShowMods();});
    private async Task Refresh()
    {
        Status.Text="Refreshing catalog…";catalog=await client.Catalog();Connection.Text=client.Offline?"Using saved catalog":"Catalog connected";ReadInstalled();ShowMods();Status.Text="Ready. Choose a release before installing.";
    }
    private CatalogRelease[] Releases(CatalogMod mod)=>mod.Releases.Where(r=>(r.Status is "official" or "reviewed")&&(Beta.IsChecked==true||r.Channel=="stable")).OrderByDescending(r=>SemVersion.Parse(r.Version)).ToArray();
    private CatalogRelease? ChosenRelease(CatalogMod mod)
    {
        var releases=Releases(mod);return chosenVersions.TryGetValue(mod.Id,out var version)?releases.FirstOrDefault(r=>r.Version==version)??releases.FirstOrDefault():releases.FirstOrDefault();
    }
    private void ReadInstalled()
    {
        installedState=installer?.State()??new();existingFiles.Clear();
        if(installer==null)return;string plugins=Path.Combine(installer.Game,"BepInEx","plugins");
        if(Directory.Exists(plugins))foreach(string file in Directory.EnumerateFiles(plugins,"*.dll",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true}))existingFiles.Add(Path.GetFileName(file));
    }
    private string InstalledLabel(CatalogMod mod)
    {
        if(installedState.Packages.TryGetValue(mod.Id,out var package))return package.Manifest.Version+(package.Enabled?"":" · Off");
        bool present=mod.Id=="bepinex.bepinex5"?installer!=null&&File.Exists(Path.Combine(installer.Game,"BepInEx","core","BepInEx.dll")):existingFiles.Contains(mod.Name+".dll");
        return present?"Unmanaged":"Not installed";
    }
    private void ShowMods()
    {
        if(ModList==null||Search==null||CategoryFilter==null)return;
        string q=Search.Text??"",selected=(ModList.SelectedItem as Item)?.Mod.Id??"";
        int category=CategoryFilter.SelectedIndex;
        bool Filter(CatalogMod mod)=>category switch{1=>mod.Official,2=>mod.Category=="utilities",3=>mod.Category=="private-room-gameplay",4=>mod.Category=="developer-tools",_=>true};
        rebuilding=true;
        try
        {
            var items=catalog.Mods.Where(m=>(m.Name+" "+m.Summary+" "+m.Author).Contains(q,StringComparison.OrdinalIgnoreCase)&&Filter(m)&&(!installedOnly||InstalledLabel(m)!="Not installed")).OrderBy(m=>m.Category).ThenBy(m=>m.Name).Select(m=>
            {
                var release=ChosenRelease(m);if(release==null)chosenMods.Remove(m.Id);
                return new Item(m,InstalledLabel(m),release?.Version??"No stable release",chosenMods.Contains(m.Id),release!=null,SelectionChanged);
            }).ToArray();
            ModList.ItemsSource=new ObservableCollection<Item>(items);
            ModList.SelectedItem=items.FirstOrDefault(i=>i.Mod.Id==selected)??items.FirstOrDefault();
        }
        finally{rebuilding=false;}
        Detail();UpdateSelection();
    }
    private void SelectionChanged(Item item)
    {
        if(item.IsChecked&&item.CanInstall)chosenMods.Add(item.Mod.Id);else chosenMods.Remove(item.Mod.Id);UpdateSelection();
    }
    private void UpdateSelection()
    {
        if(SelectionSummary==null)return;SelectionSummary.Text=chosenMods.Count+" selected · "+ModList.Items.Count+" shown";
        InstallSelectedButton.IsEnabled=chosenMods.Count>0&&installer!=null;
        if(InstallButton!=null)InstallButton.IsEnabled=installer!=null&&Versions.SelectedItem is CatalogRelease;
    }
    private void UseGame()
    {
        if(processing)throw new InvalidOperationException("Wait for the installation queue before changing game folders");
        installer=new(GamePath.Text);preferences.Game=installer.Game;GameLabel.Text=installer.Game;Save();ReadInstalled();ShowMods();RefreshProfiles();
    }
    private void Detect()
    {
        string? game=SteamDetection.Detect().FirstOrDefault();if(game==null){Status.Text="Steam installation not found. Choose the game directory in Settings.";return;}GamePath.Text=game;UseGame();
    }
    private void Panel(string name)
    {
        Library.Visibility=name=="library"?Visibility.Visible:Visibility.Collapsed;SettingsPanel.Visibility=name=="settings"?Visibility.Visible:Visibility.Collapsed;ProfilesPanel.Visibility=name=="profiles"?Visibility.Visible:Visibility.Collapsed;
        StudioPanel.Visibility=name=="studio"?Visibility.Visible:Visibility.Collapsed;
        NavMods.Tag=name=="library"&&!installedOnly?"active":null;
        NavInstalled.Tag=name=="library"&&installedOnly?"active":null;
        NavProfiles.Tag=name=="profiles"?"active":null;
        NavTools.Tag=name=="settings"?"active":null;
        NavStudio.Tag=name=="studio"?"active":null;
    }
    private void DiscoverClick(object sender,RoutedEventArgs e){installedOnly=false;Heading.Text="Mods";Panel("library");ShowMods();}
    private void InstalledClick(object sender,RoutedEventArgs e){installedOnly=true;Heading.Text="Installed mods";Panel("library");ShowMods();}
    private void ProfilesClick(object sender,RoutedEventArgs e){Panel("profiles");RefreshProfiles();}
    private void SettingsClick(object sender,RoutedEventArgs e)=>Panel("settings");
    private void StudioClick(object sender,RoutedEventArgs e){Panel("studio");StudioUrl.Text=client.Origin+"/chudmods/dashboard";}
    private void CopyStudioClick(object sender,RoutedEventArgs e){Clipboard.SetText(StudioUrl.Text);Status.Text="Creator studio link copied.";}
    private async void RefreshClick(object sender,RoutedEventArgs e)=>await Run(Refresh);
    private void SearchChanged(object sender,RoutedEventArgs e)=>ShowMods();
    private void CategoryChanged(object sender,SelectionChangedEventArgs e)=>ShowMods();
    private void SelectedMod(object sender,SelectionChangedEventArgs e){if(!rebuilding)Detail();}
    private void Detail()
    {
        if(ModList.SelectedItem is not Item item)
        {
            DetailName.Text="No matching mods";DetailText.Text="Change the search or category to see more mods.";Versions.ItemsSource=null;Versions.IsEnabled=false;
            InstallButton.IsEnabled=EnableButton.IsEnabled=RemoveButton.IsEnabled=RepairButton.IsEnabled=SourceButton.IsEnabled=false;Compatibility.Text="";ReleaseNotes.Document=ReleaseMarkdown.Document(null);NotesSection.Header="Release notes";return;
        }
        DetailName.Text=item.Name;DetailText.Text=item.Summary;
        var releases=Releases(item.Mod);Versions.ItemsSource=releases;Versions.IsEnabled=releases.Length>0;Versions.SelectedItem=ChosenRelease(item.Mod);
        bool managed=installedState.Packages.TryGetValue(item.Mod.Id,out var package);
        EnableButton.IsEnabled=managed&&item.Mod.Id!="bepinex.bepinex5"&&!processing;
        EnableButton.Content=package?.Enabled==false?"Enable":"Disable";
        RemoveButton.IsEnabled=managed&&!processing;RepairButton.IsEnabled=managed&&package?.Enabled==true&&package.CacheKey.Length>0&&!processing;
        SourceButton.IsEnabled=Uri.TryCreate(item.Mod.Repository,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.Host=="github.com";
        VersionChanged(Versions,new SelectionChangedEventArgs(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,Array.Empty<object>(),Array.Empty<object>()));
    }
    private void VersionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Compatibility==null)return;
        if(Versions.SelectedItem is not CatalogRelease release)
        {
            Compatibility.Text=ModList.SelectedItem==null?"":"No stable release. Turn on Beta releases to see development versions.";ReleaseNotes.Document=ReleaseMarkdown.Document(null);NotesSection.Header="Release notes";InstallButton.IsEnabled=false;return;
        }
        if(ModList.SelectedItem is Item item){chosenVersions[item.Mod.Id]=release.Version;item.Available=release.Version;}
        Compatibility.Text=(release.Status=="official"?"Official source":"Reviewed release")+" · "+release.Channel+"\n"+(release.GameVersions?.Length>0?string.Join(", ",release.GameVersions):"Game compatibility not independently tested.");
        Compatibility.ToolTip="SHA-256: "+release.Sha256;ReleaseNotes.Document=ReleaseMarkdown.Document(release.Changelog);NotesSection.Header="Release notes · "+release.Version;InstallButton.IsEnabled=installer!=null;
    }
    private async void InstallClick(object sender,RoutedEventArgs e)
    {
        if(ModList.SelectedItem is Item item)await QueueInstall([item.Mod.Id]);
    }
    private async void InstallSelectedClick(object sender,RoutedEventArgs e)=>await QueueInstall(chosenMods.ToArray());
    private void SelectVisibleClick(object sender,RoutedEventArgs e){foreach(var item in ModList.Items.Cast<Item>())if(item.CanInstall)item.IsChecked=true;}
    private void ClearSelectionClick(object sender,RoutedEventArgs e){chosenMods.Clear();foreach(var item in ModList.Items.Cast<Item>())item.IsChecked=false;UpdateSelection();}
    private async Task QueueInstall(string[] ids)
    {
        await Run(async()=>
        {
            if(installer==null)throw new IOException("Select your game folder under Tools & settings first.");
            var requests=ids.Select(id=>catalog.Mods.Single(m=>m.Id==id)).Select(mod=>new Dependency(mod.Id,"="+(ChosenRelease(mod)?.Version??throw new InvalidOperationException("No release selected for "+mod.Name)))).ToArray();
            if(requests.Length==0)return;bool beta=Beta.IsChecked==true;var plan=Resolver.Resolve(catalog,requests,beta);
            string details=string.Join("\n",plan.Take(12).Select(p=>p.Mod.Name+" "+p.Release.Version));
            if(MessageBox.Show("Install / update these mods and dependencies?\n\n"+details+"\n\nClose Gorilla Tag first. Existing unmanaged files will not be overwritten.","Review selection",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            queue.Enqueue(new(installer,catalog,requests,beta,string.Join(", ",ids.Select(id=>catalog.Mods.Single(m=>m.Id==id).Name))));await ProcessQueue();
        });
    }
    private async Task ProcessQueue()
    {
        if(processing)return;processing=true;cancellation.Dispose();cancellation=new();Detail();
        try
        {
            while(queue.TryDequeue(out var batch))
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var progress=new Progress<ChudMods.Core.Progress>(p=>{Status.Text=p.Phase+": "+p.Message;DownloadProgress.Value=p.Total>0?100.0*p.Done/p.Total:0;});
                await Task.Run(()=>client.Install(batch.Target,batch.Catalog,batch.Requests,batch.Beta,progress,cancellation.Token),cancellation.Token);
                foreach(var request in batch.Requests)chosenMods.Remove(request.Id);ReadInstalled();ShowMods();Status.Text="Installed / updated: "+batch.Label;
            }
        }
        catch{queue.Clear();throw;}
        finally{processing=false;DownloadProgress.Value=0;Detail();UpdateSelection();}
    }
    private async void EnableClick(object sender,RoutedEventArgs e)
    {
        if(installer!=null&&ModList.SelectedItem is Item i&&installer.State().Packages.TryGetValue(i.Mod.Id,out var p))await Local(()=>installer.SetEnabled(i.Mod.Id,!p.Enabled));
    }
    private async void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(installer!=null&&ModList.SelectedItem is Item i&&MessageBox.Show("Remove managed files for "+i.Name+"?","Remove mod",MessageBoxButton.YesNo)==MessageBoxResult.Yes)await Local(()=>installer.Remove(i.Mod.Id));
    }
    private async void RepairClick(object sender,RoutedEventArgs e){if(installer!=null&&ModList.SelectedItem is Item i)await Local(()=>installer.Repair(i.Mod.Id));}
    private void SourceClick(object sender,RoutedEventArgs e)
    {
        if(ModList.SelectedItem is Item i&&Uri.TryCreate(i.Mod.Repository,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.Host=="github.com"){Clipboard.SetText(uri.AbsoluteUri);Status.Text="GitHub source link copied.";}
    }
    private void BrowseClick(object sender,RoutedEventArgs e){var dialog=new OpenFolderDialog{Title="Select Gorilla Tag installation"};if(dialog.ShowDialog()==true)GamePath.Text=dialog.FolderName;}
    private void DetectClick(object sender,RoutedEventArgs e){try{Detect();}catch(Exception ex){Status.Text=ex.Message;}}
    private void SaveGameClick(object sender,RoutedEventArgs e){try{UseGame();Status.Text="Game folder saved.";}catch(Exception ex){Status.Text=ex.Message;}}
    private void Folder(string relative)
    {
        if(installer==null)return;
        try{string path=Packages.SafePath(installer.Game,relative);Directory.CreateDirectory(path);var start=new ProcessStartInfo("explorer.exe"){UseShellExecute=false};start.ArgumentList.Add(path);Process.Start(start)?.Dispose();}
        catch(Exception ex){Status.Text=ex.Message;}
    }
    private void PluginsClick(object sender,RoutedEventArgs e)=>Folder("BepInEx/plugins");
    private void ConfigClick(object sender,RoutedEventArgs e)=>Folder("BepInEx/config");
    private void RefreshProfiles(){if(installer==null)return;ProfileList.ItemsSource=new[]{"Vanilla"}.Concat(new Profiles(installer).List().Select(p=>p.Name)).Distinct().ToArray();ProfileList.SelectedIndex=0;}
    private async void ApplyProfileClick(object sender,RoutedEventArgs e){if(installer!=null&&ProfileList.SelectedItem is string name)await Local(()=>new Profiles(installer).Apply(name));}
    private async void SaveProfileClick(object sender,RoutedEventArgs e){if(installer!=null){string name=ProfileName.Text;await Local(()=>new Profiles(installer).Save(name));RefreshProfiles();}}
    private async void ImportProfileClick(object sender,RoutedEventArgs e)
    {
        if(installer==null)return;var dialog=new OpenFileDialog{Filter="ChudMods profile|*.json"};if(dialog.ShowDialog()==true){await Local(()=>new Profiles(installer).Import(dialog.FileName));RefreshProfiles();}
    }
    private void ExportProfileClick(object sender,RoutedEventArgs e)
    {
        if(installer==null||ProfileList.SelectedItem is not string name||name=="Vanilla")return;var dialog=new SaveFileDialog{Filter="ChudMods profile|*.json",FileName=name+".json"};if(dialog.ShowDialog()==true)try{new Profiles(installer).Export(name,dialog.FileName);}catch(Exception ex){Status.Text=ex.Message;}
    }
    private string configRelative="",configHash="";
    private void EditConfigClick(object sender,RoutedEventArgs e)
    {
        if(installer==null)return;
        var dialog=new OpenFileDialog{InitialDirectory=Path.Combine(installer.Game,"BepInEx","config"),Filter="Config files|*.cfg;*.json"};
        if(dialog.ShowDialog()!=true)return;
        try{string relative=Path.GetRelativePath(installer.Game,dialog.FileName).Replace('\\','/');if(!relative.StartsWith("BepInEx/config/",StringComparison.OrdinalIgnoreCase))throw new IOException("Select a game config file");string file=Packages.SafePath(installer.Game,relative);if(new FileInfo(file).Length>1024*1024)throw new IOException("Config exceeds 1 MiB");configRelative=relative;configHash=Packages.HashFile(file);ConfigEditor.Text=File.ReadAllText(file);ConfigEditor.Visibility=Visibility.Visible;}
        catch(Exception ex){Status.Text=ex.Message;}
    }
    private async void SaveConfigClick(object sender,RoutedEventArgs e)
    {
        if(installer==null||configRelative.Length==0)return;string content=ConfigEditor.Text;
        await Run(async()=>{await Task.Run(()=>installer.EditConfiguration(configRelative,content,configHash));configHash=Packages.HashFile(Packages.SafePath(installer.Game,configRelative));Status.Text="Configuration saved.";});
    }
    private void AuditClick(object sender,RoutedEventArgs e){try{Diagnostics.Text=installer==null?"Choose a game folder":string.Join('\n',installer.Audit());if(Diagnostics.Text.Length==0)Diagnostics.Text="Managed files match their recorded hashes.";}catch(Exception ex){Status.Text=ex.Message;}}
    private void DuplicatesClick(object sender,RoutedEventArgs e){try{Diagnostics.Text=installer==null?"Choose a game folder":string.Join('\n',installer.Duplicates());if(Diagnostics.Text.Length==0)Diagnostics.Text="No duplicate DLL filenames found. Nothing removed.";}catch(Exception ex){Status.Text=ex.Message;}}
    private void CancelClick(object sender,RoutedEventArgs e){queue.Clear();cancellation.Cancel();}
    private void Theme(bool light)
    {
        preferences.Theme=light?"light":"dark";
        foreach(var pair in new Dictionary<string,string>{{"Background",light?"#F4F6F0":"#0B0F0D"},{"Surface",light?"#FFFFFF":"#151B17"},{"Panel",light?"#E4EADF":"#202921"},{"Text",light?"#192218":"#EDF3ED"},{"Muted",light?"#4D614D":"#A5B1A7"},{"Line",light?"#B6C6B1":"#344037"}})Application.Current.Resources[pair.Key]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value));
    }
    private void SetAccent(string hex){if(Regex.IsMatch(hex,"^#[0-9a-fA-F]{6}$")){Application.Current.Resources["Accent"]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));preferences.Accent=hex;AccentColor.Text=hex;}}
    private void DarkClick(object sender,RoutedEventArgs e){Theme(false);Save();}
    private void LightClick(object sender,RoutedEventArgs e){Theme(true);Save();}
    private void AccentClick(object sender,RoutedEventArgs e){SetAccent(AccentColor.Text);Save();}
    private void HandleProtocol()
    {
        string? input=Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();if(input==null)return;
        if(!Uri.TryCreate(input,UriKind.Absolute,out var uri)||uri.Scheme!="chudmods"||uri.Host!="install"||uri.Query.Length>160)throw new InvalidDataException("Invalid ChudMods link");
        string id=Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));Packages.Id(id);var mod=catalog.Mods.FirstOrDefault(m=>m.Id==id)??throw new InvalidDataException("Project not in catalog");
        Beta.IsChecked=true;ShowMods();ModList.SelectedItem=ModList.Items.Cast<Item>().First(i=>i.Mod.Id==id);
        string requested=Uri.UnescapeDataString(uri.Query.StartsWith("?version=")?uri.Query[9..]:"");if(requested.Length>0)Versions.SelectedItem=mod.Releases.FirstOrDefault(r=>r.Version==requested);
        Status.Text="Review the selected release, then choose Install. Links never install automatically.";
    }
}

