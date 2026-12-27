using NAudio.Wave;
namespace MusicLab;

public sealed partial class TerritoryService
{
    static string LowDataVariant(string mix)
    {
        string path=Path.ChangeExtension(mix,"mp3");
        try
        {
            using var input=new AudioFileReader(mix);using var resampled=new MediaFoundationResampler(input,new WaveFormat(44100,16,1)){ResamplerQuality=40};
            MediaFoundationEncoder.EncodeToMp3(resampled,path,64000);
            if(!File.Exists(path)||new FileInfo(path).Length>=new FileInfo(mix).Length){if(File.Exists(path))File.Delete(path);return "";}
            return path;
        }
        catch(Exception e)when(e is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or ArgumentException)
        {AppLog.Write("low-data-variant",e.GetType().Name);try{File.Delete(path);}catch(IOException){}return "";}
    }
    bool UseLowData(TerritoryRecording r,string? viewer)=>viewer!=null&&Preferences(viewer).LowData&&r.LowDataFile.Length>0&&File.Exists(store.PathFor(r.LowDataFile));
    string PlaybackUrl(TerritoryRecording r,string? viewer)=>!VisibleRecording(r,viewer)?"":UseLowData(r,viewer)?Media("recordinglow-"+r.Id,r.LowDataFile):Media("recording-"+r.Id,r.MixFile);
}
