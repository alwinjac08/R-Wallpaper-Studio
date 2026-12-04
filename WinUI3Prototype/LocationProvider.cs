using System.Diagnostics;
using System.Text.Json;
using Windows.Devices.Geolocation;

namespace WallpaperStudio;

// A windowless worker owned by the legacy tray engine. Uses the same Windows
// location API as the map, independently of whether the settings window is open.
internal static class LocationProvider
{
    public static async Task RunAsync(int parentId)
    {
        using var parent=Process.GetProcessById(parentId);
        if(!string.Equals(parent.MainModule?.FileName,Path.Combine(AppContext.BaseDirectory,"WallpaperService.exe"),StringComparison.OrdinalIgnoreCase))return;
        string directory=WallpaperStudioShared.StudioPaths.DataDirectory;
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"current-location.json");
        var providerStart=DateTimeOffset.UtcNow;
        Geolocator? locator=null;
        int consecutiveFailures=0;
        bool hadUsableFix=false;
        bool firstPoll=true;
        while(!parent.HasExited)
        {
            object? result=null;
            try
            {
                locator??=new Geolocator { DesiredAccuracyInMeters=50 };
                var maxAge=firstPoll?TimeSpan.FromSeconds(30):TimeSpan.FromSeconds(25);
                var timeout=firstPoll?TimeSpan.FromSeconds(5):TimeSpan.FromSeconds(15);
                firstPoll=false;
                var position=await locator.GetGeopositionAsync(maxAge,timeout).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
                var point=position.Coordinate.Point.Position;
                // A successful cached fix can precede LocationStatus changing to Ready.
                // Accept stationary fixes from this worker session while LocationStatus is Ready,
                // refreshing the report timestamp so Windows Wi-Fi caching does not drop a valid stationary location.
                bool usableFresh=LocationQuality.IsUsable(position.Coordinate,DateTimeOffset.UtcNow.AddSeconds(-30));
                bool usableStationary=!usableFresh && locator.LocationStatus==PositionStatus.Ready &&
                    position.Coordinate.Timestamp>=providerStart.AddSeconds(-30) &&
                    LocationQuality.IsUsable(position.Coordinate,DateTimeOffset.MinValue);
                bool usable=usableFresh||usableStationary;
                long reportTimestamp=usableStationary?DateTimeOffset.UtcNow.ToUnixTimeSeconds():position.Coordinate.Timestamp.ToUnixTimeSeconds();
                result=new { available=usable,latitude=point.Latitude,longitude=point.Longitude,
                    accuracy=position.Coordinate.Accuracy,source=position.Coordinate.PositionSource.ToString(),
                    timestamp=reportTimestamp,providerId=Environment.ProcessId };
                consecutiveFailures=0;
                hadUsableFix=usable;
            }
            catch
            {
                locator=null;
                consecutiveFailures++;
                if(!hadUsableFix || consecutiveFailures>=3 || locator?.LocationStatus is PositionStatus.Disabled or PositionStatus.NotAvailable)
                {
                    hadUsableFix=false;
                    result=new { available=false,timestamp=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),providerId=Environment.ProcessId };
                }
            }
            if(parent.HasExited)return;
            if(result!=null)
            {
                string temp=path+"."+Environment.ProcessId+".tmp";
                try { await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(result)); if(!parent.HasExited)File.Move(temp,path,true); }
                finally { if(File.Exists(temp))File.Delete(temp); }
            }
            for(int i=0;i<5&&!parent.HasExited;i++)await Task.Delay(1000);
        }
    }
}
