using System.Diagnostics;
using System.Text.Json;

namespace WallpaperStudio;

internal static class VideoHost
{
    public static async Task RunAsync(int parentId,string path,string statusPath)
    {
        using var parent=Process.GetProcessById(parentId);
        if(!string.Equals(parent.MainModule?.FileName,Path.Combine(AppContext.BaseDirectory,"WallpaperWorker.exe"),StringComparison.OrdinalIgnoreCase))return;
        VideoWallpaperWindow? video=null;
        string ctrlPath=statusPath+".ctrl.json";
        bool lastMuted=true;
        try
        {
            if(File.Exists(ctrlPath))
            {
                try { using var doc=JsonDocument.Parse(File.ReadAllText(ctrlPath)); lastMuted=doc.RootElement.GetProperty("muted").GetBoolean(); } catch { }
            }
            video=new VideoWallpaperWindow(path,lastMuted);
            while(!parent.HasExited)
            {
                if(File.Exists(ctrlPath))
                {
                    try
                    {
                        using var doc=JsonDocument.Parse(File.ReadAllText(ctrlPath));
                        bool muted=doc.RootElement.GetProperty("muted").GetBoolean();
                        if(muted!=lastMuted) { video.SetMuted(muted); lastMuted=muted; }
                    } catch { }
                }
                string text=JsonSerializer.Serialize(new { playing=video.IsPlaying,ready=video.HasRenderSurface,position=video.PlaybackPosition.TotalMilliseconds,error=video.Failure });
                await File.WriteAllTextAsync(statusPath+".tmp",text);File.Move(statusPath+".tmp",statusPath,true);
                if(video.Failure!=null)break;
                await Task.Delay(500);
            }
        }
        catch(Exception ex)
        {
            await File.WriteAllTextAsync(statusPath,JsonSerializer.Serialize(new { playing=false,ready=false,error=ex.Message }));
        }
        finally { video?.Close(); }
    }
}
