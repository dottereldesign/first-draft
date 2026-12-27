using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

internal static class YouTubeBeat
{
    // 24 minutes of stereo 44.1 kHz audio fits the same 128M sample ceiling
    // as a local instrumental. Reject long clips rather than importing a cut.
    const int MaxSeconds=24*60;
    const string InvalidLink="Paste a single YouTube video link, for example https://youtu.be/…";
    const string Unavailable="YouTube couldn't provide this audio. Check the link and connection, or add an audio file you have permission to use.";

    internal static string VideoUrl(string input)
    {
        input=input.Trim();
        if(input.Length is 0 or >4096||input.Any(char.IsWhiteSpace)||input.Any(char.IsControl)||input.Contains('\\'))
            throw new InvalidDataException(InvalidLink);
        if(!input.Contains("://",StringComparison.Ordinal))input="https://"+input;
        if(!Uri.TryCreate(input,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http")||
           !uri.IsDefaultPort||uri.UserInfo.Length!=0)
            throw new InvalidDataException(InvalidLink);
        string[] parts=uri.AbsolutePath.Trim('/').Split('/');
        string? id=null;
        if(uri.IdnHost is "youtu.be" or "www.youtu.be")
        {
            if(parts.Length==1)id=parts[0];
        }
        else if(uri.IdnHost is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
        {
            if(parts is ["watch"])
            {
                foreach(string pair in uri.Query.TrimStart('?').Split('&'))
                {
                    if(!pair.StartsWith("v=",StringComparison.Ordinal))continue;
                    if(id!=null)throw new InvalidDataException(InvalidLink);
                    id=pair[2..];
                }
            }
            else if(parts is ["shorts" or "embed" or "live",var video])id=video;
        }
        if(id==null||!Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{11}\z"))
            throw new InvalidDataException(InvalidLink);
        // Never forward arbitrary hosts, playlists, share tokens or search terms.
        return "https://www.youtube.com/watch?v="+id;
    }

    internal static string Title(string? raw)
    {
        string name=string.Join(" ",(raw??"").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        name=string.Concat(name.Where(c=>!char.IsControl(c)));
        if(name.Length>180)name=name[..(char.IsHighSurrogate(name[179])?179:180)].TrimEnd();
        return string.IsNullOrWhiteSpace(name)?"YouTube beat":name;
    }

    internal static string[] DownloadArgs(string input,BeatImportTools tools)=>[
        "--ignore-config","--no-plugin-dirs","--no-remote-components","--no-cache-dir","--no-playlist",
        "--no-js-runtimes","--js-runtimes","deno:"+tools.Runtime,
        "--no-progress","--no-warnings","--no-simulate","--no-mtime","--fixup","never",
        "--socket-timeout","20","--retries","2","--fragment-retries","2","--abort-on-unavailable-fragments",
        "--match-filters",$"!is_live & duration<={MaxSeconds}","--max-filesize","256M",
        "--format","bestaudio/best","--output","source.media",
        "--print-to-file","after_move:%(title)j","title.json","--",VideoUrl(input)
    ];

    internal static async Task ConvertAsync(AudioJobs jobs,BeatImportTools tools,string folder,CancellationToken token)
    {
        await jobs.Run(tools.Converter,[
            "-nostdin","-hide_banner","-loglevel","error","-xerror","-n",
            "-protocol_whitelist","file,pipe","-i","source.media","-map","0:a:0","-vn","-sn","-dn",
            "-map_metadata","-1","-ac","2","-ar","44100","-c:a","pcm_s16le","-t",(MaxSeconds+1).ToString(),"beat.wav"
        ],folder,token);
    }

    // The caller owns this temporary folder. No network result is committed
    // until decoding, waveform generation and analysis have all succeeded.
    internal static async Task<(Project Project,AudioData Audio)> PrepareAsync(
        string input,string folder,BeatImportTools tools,IProgress<string> progress,CancellationToken token)
    {
        var args=DownloadArgs(input,tools);
        progress.Report("Checking import tools…");
        try{await tools.EnsureAsync(progress,token);}
        catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Could not set up the import tools. Check your connection and free space, then try again.");
        }
        using var jobs=new AudioJobs();
        progress.Report("Downloading audio from YouTube…");
        try
        {
            await jobs.Run(tools.Downloader,args,folder,token);
        }
        catch(IOException ex)
        {
            // Keep subprocess output, URLs and temporary file names out of the command log.
            if(ex.Message.Contains("sign in",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("private video",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("YouTube requires sign-in for this link. Use a public video or add a local file.");
            throw new InvalidOperationException(Unavailable);
        }
        token.ThrowIfCancellationRequested();
        var source=new FileInfo(Path.Combine(folder,"source.media"));
        if(!source.Exists||source.Length is 0 or >268435456)
            throw new InvalidDataException("Choose an available video up to 24 minutes with audio under 256 MB.");
        string? raw=null;
        var title=new FileInfo(Path.Combine(folder,"title.json"));
        if(title.Exists&&title.Length is >0 and <=16384)
        {
            try{raw=JsonSerializer.Deserialize<string>(await File.ReadAllTextAsync(title.FullName,token));}
            catch(JsonException){}
        }
        progress.Report("Converting to stereo WAV…");
        try{await ConvertAsync(jobs,tools,folder,token);}
        catch(IOException){throw new InvalidDataException("This audio could not be converted. Try a different video or add a local file.");}
        token.ThrowIfCancellationRequested();
        progress.Report("Building the waveform and analysing tempo and key…");
        var ready=LibraryStore.PrepareImport(Path.Combine(folder,"beat.wav"),Title(raw),token);
        if(ready.Audio.Duration>MaxSeconds)throw new InvalidDataException("Choose a video up to 24 minutes long.");
        return ready;
    }
}
