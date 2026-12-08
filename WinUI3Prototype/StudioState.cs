using System.Globalization;
using System.Text.Json;

namespace WallpaperStudio;

public enum WallpaperRole { Default, LockScreen, Location }

public sealed record WallpaperImage(string Id, string Name, string DisplayPath, string Source,
    string SizeText, string ModifiedText);

public sealed class StudioState
{
    public WallpaperImage DefaultImage { get; set; } = BuiltIn("default", "Sample-default.png", "Placeholder.png", "1.33MB");
    public WallpaperImage IndependentLockImage { get; set; } = BuiltIn("lock", "Sample-lock.png", "PlaceholderAlternate.png", "9.78MB");
    public WallpaperImage LocationImage { get; set; }
    public bool MatchDefault { get; set; }
    public bool MatchHomeScreen { get; set; }
    public bool DefaultCarouselEnabled { get; set; }
    public bool CarouselEnabled { get; set; }
    public bool DefaultAudioAllowed { get; set; } = true;
    public bool LocationAudioAllowed { get; set; } = true;
    public bool AnyCarouselEnabled => DefaultCarouselEnabled || CarouselEnabled;
    public int RotationMinutes { get; set; }=15;
    public int RangeMeters { get; set; }=150;
    public string? SelectedDefaultImageId { get; private set; }
    public string? SelectedImageId { get; private set; }
    public List<WallpaperImage> DefaultCarouselImages { get; } = [];
    public List<WallpaperImage> CarouselImages { get; }
    public WallpaperImage EffectiveLockImage => MatchDefault ? DefaultImage : IndependentLockImage;
    public WallpaperImage? SelectedDefaultImage => DefaultCarouselImages.Find(i => i.Id == SelectedDefaultImageId);
    public WallpaperImage? SelectedImage => CarouselImages.Find(i => i.Id == SelectedImageId);

    public StudioState()
    {
        var cafe = BuiltIn("cafe", "Sample-location.png", "Placeholder.png", "1.86MB");
        CarouselImages = [BuiltIn("home", "Sample-alternate.png", "PlaceholderAlternate.png", "1.86MB"), cafe];
        DefaultCarouselImages = [DefaultImage];
        LocationImage = cafe;
    }

    private static WallpaperImage BuiltIn(string id, string name, string asset, string size) =>
        new(id, name, Path.Combine(AppContext.BaseDirectory,"Assets",asset), "ms-appx:///Assets/" + asset, size, "10-09-2026");

    public WallpaperImage ForRole(WallpaperRole role) => role switch
    {
        WallpaperRole.Default => DefaultImage,
        WallpaperRole.LockScreen => EffectiveLockImage,
        _ => LocationImage
    };

    public List<WallpaperImage> CarouselFor(WallpaperRole role) => role == WallpaperRole.Default ? DefaultCarouselImages : CarouselImages;
    public string? SelectedIdFor(WallpaperRole role) => role == WallpaperRole.Default ? SelectedDefaultImageId : SelectedImageId;
    public WallpaperImage? SelectedFor(WallpaperRole role) => role == WallpaperRole.Default ? SelectedDefaultImage : SelectedImage;

    public void ChooseImage(WallpaperRole role, WallpaperImage image)
    {
        switch(role)
        {
            case WallpaperRole.Default:
                DefaultImage=image;
                AddImage(image,WallpaperRole.Default);
                break;
            case WallpaperRole.LockScreen: IndependentLockImage=image; break;
            case WallpaperRole.Location:
                LocationImage=image;
                AddImage(image,WallpaperRole.Location);
                break;
        }
    }

    public void AddImage(WallpaperImage image, WallpaperRole role = WallpaperRole.Location)
    {
        var list = CarouselFor(role);
        if(!list.Any(i=>i.Id==image.Id)) list.Add(image);
    }
    public void ReplaceImage(WallpaperImage oldItem, WallpaperImage newItem, WallpaperRole role)
    {
        var list = CarouselFor(role);
        int idx = list.FindIndex(i => i.Id == oldItem.Id);
        if(idx >= 0) list[idx] = newItem;
        else AddImage(newItem, role);
        if(role == WallpaperRole.Default)
        {
            if(DefaultImage.Id == oldItem.Id) DefaultImage = newItem;
            if(SelectedDefaultImageId == oldItem.Id) SelectedDefaultImageId = newItem.Id;
        }
        else if(role == WallpaperRole.Location)
        {
            if(LocationImage.Id == oldItem.Id) LocationImage = newItem;
            if(SelectedImageId == oldItem.Id) SelectedImageId = newItem.Id;
        }
    }

    public void SelectImage(string id, WallpaperRole role = WallpaperRole.Location)
    {
        var list = CarouselFor(role);
        if(list.Any(i=>i.Id==id))
        {
            if(role == WallpaperRole.Default) SelectedDefaultImageId = id;
            else SelectedImageId = id;
        }
    }
    public void ClearSelection(WallpaperRole role = WallpaperRole.Location)
    {
        if(role == WallpaperRole.Default) SelectedDefaultImageId = null;
        else SelectedImageId = null;
    }
    public void MoveCarouselImage(string id,int destination, WallpaperRole role = WallpaperRole.Location)
    {
        var list = CarouselFor(role);
        int source=list.FindIndex(image=>image.Id==id);
        if(source<0)return;
        destination=Math.Clamp(destination,0,list.Count-1);
        if(source==destination)return;
        var image=list[source];list.RemoveAt(source);list.Insert(destination,image);
    }

    public void SetSelectedActive(WallpaperRole role = WallpaperRole.Location)
    {
        if(role == WallpaperRole.Default) { if(SelectedDefaultImage is { } d) DefaultImage = d; }
        else if(SelectedImage is { } image) LocationImage=image;
    }

    public void RemoveSelected(WallpaperRole role = WallpaperRole.Location)
    {
        var list = CarouselFor(role);
        var selected = SelectedFor(role);
        if(selected == null) return;
        int index=list.IndexOf(selected);
        list.Remove(selected);
        string? nextId = list.Count==0 ? null : list[Math.Min(index,list.Count-1)].Id;
        if(role == WallpaperRole.Default) SelectedDefaultImageId = nextId;
        else SelectedImageId = nextId;
    }
}

public sealed record MapPoint(double Latitude, double Longitude)
{
    public bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude)
        && Latitude>=-90 && Latitude<=90 && Longitude>=-180 && Longitude<=180;
    public string Description => string.Create(CultureInfo.InvariantCulture,$"{Latitude:F5}, {Longitude:F5}");
    public bool IsNear(MapPoint other)
    {
        // One metre tolerance, including longitude wrap at the antimeridian.
        double lat=(other.Latitude-Latitude)*Math.PI/180;
        double lon=(other.Longitude-Longitude)*Math.PI/180;
        double a=Math.Pow(Math.Sin(lat/2),2)+Math.Cos(Latitude*Math.PI/180)*Math.Cos(other.Latitude*Math.PI/180)*Math.Pow(Math.Sin(lon/2),2);
        return 6371000*2*Math.Asin(Math.Sqrt(Math.Clamp(a,0,1)))<1;
    }
}

public sealed record SavedLocation(string Id, string Name, double Latitude, double Longitude)
{
    public MapPoint Point => new(Latitude,Longitude);
}

public sealed class LocationStore(string directory)
{
    public string FilePath => Path.Combine(directory,"saved-locations.json");
    public static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy=JsonNamingPolicy.CamelCase, WriteIndented=true };
    public List<SavedLocation> Load()
    {
        if(!File.Exists(FilePath)) return [];
        var items=JsonSerializer.Deserialize<List<SavedLocation>>(File.ReadAllText(FilePath),JsonOptions)
            ?? throw new InvalidDataException("The saved locations file is empty.");
        if(items.Any(p=>!p.Point.IsValid || string.IsNullOrWhiteSpace(p.Id)))
            throw new InvalidDataException("The saved locations file contains an invalid location.");
        return items;
    }
    public async Task SaveAsync(IReadOnlyCollection<SavedLocation> items)
    {
        if(items.Any(p=>!p.Point.IsValid)) throw new ArgumentException("Invalid map coordinates.");
        Directory.CreateDirectory(directory);
        string temporary=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary,JsonSerializer.Serialize(items,JsonOptions));
            File.Move(temporary,FilePath,true);
        }
        finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
}
