using System.IO.Compression;
using System.Security.Cryptography;

namespace MusicLab;

// First use only. These tools live in the current user's application data,
// outside the library, so a backup cannot provide executable code.
internal sealed class BeatImportTools
{
    internal sealed record Tool(string FileName, string Url, long DownloadBytes, string DownloadHash,
        string? Entry=null, string? ExecutableHash=null);

    static readonly Tool[] Tools=[
        new("yt-dlp.exe","https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe",
            23676803,"4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6"),
        new("deno.exe","https://github.com/denoland/deno/releases/download/v2.9.10/deno-x86_64-pc-windows-msvc.zip",
            44231544,"a450f28de01bcad49005eb4a1963883e871c19a0a1f642292882e5d079f3482d",
            "deno.exe","428008EA031E5DE664A50D321E1F628BDE45D6D40D333E861868B1AF412340B2"),
        new("ffmpeg.exe","https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",
            119467219,"b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
            "ffmpeg-9.1-essentials_build/bin/ffmpeg.exe","ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07")
    ];

    internal static readonly BeatImportTools Local=new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","BeatTools"));
    readonly string root;
    internal BeatImportTools(string root)=>this.root=root;
    string PathFor(Tool tool)=>Path.Combine(root,tool.DownloadHash[..16],tool.FileName);
    public string Downloader=>PathFor(Tools[0]);
    public string Runtime=>PathFor(Tools[1]);
    public string Converter=>PathFor(Tools[2]);
    public bool Installed=>Tools.All(t=>File.Exists(PathFor(t)));

    static async Task<bool> Verified(string file,string hash,CancellationToken token)
    {
        if(!File.Exists(file))return false;
        await using var data=File.OpenRead(file);
        var actual=await SHA256.HashDataAsync(data,token);
        return Convert.ToHexString(actual).Equals(hash,StringComparison.OrdinalIgnoreCase);
    }

    public async Task EnsureAsync(IProgress<string> progress,CancellationToken token)
    {
        using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(5)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FirstDraft/1");
        foreach(var tool in Tools)
        {
            token.ThrowIfCancellationRequested();
            string target=PathFor(tool),hash=tool.ExecutableHash??tool.DownloadHash;
            if(await Verified(target,hash,token))continue;
            string folder=Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(folder);
            string temporary=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                string label="Setting up "+Path.GetFileNameWithoutExtension(target);
                progress.Report(label+"…");
                using var response=await client.GetAsync(tool.Url,HttpCompletionOption.ResponseHeadersRead,token);
                response.EnsureSuccessStatusCode();
                await using(var source=await response.Content.ReadAsStreamAsync(token))
                await using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                {
                    long bytes=0;int percent=-1;
                    byte[] buffer=new byte[81920];
                    int count;
                    while((count=await source.ReadAsync(buffer,token))>0)
                    {
                        bytes+=count;
                        if(bytes>tool.DownloadBytes)throw new InvalidDataException("Unexpected import tool size.");
                        await file.WriteAsync(buffer.AsMemory(0,count),token);
                        int current=(int)(bytes*100/tool.DownloadBytes);
                        if(current!=percent){percent=current;progress.Report($"{label} · {percent}%");}
                    }
                }
                if(!await Verified(temporary,tool.DownloadHash,token))
                    throw new InvalidDataException("The import tool download failed verification. Try again.");
                if(tool.Entry!=null)
                {
                    using var zip=ZipFile.OpenRead(temporary);
                    var entry=zip.GetEntry(tool.Entry)??throw new InvalidDataException("Missing import tool.");
                    await using var source=entry.Open();
                    await using var output=new FileStream(temporary+".unpacked",FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                    await source.CopyToAsync(output,token);
                }
                string binary=tool.Entry==null?temporary:temporary+".unpacked";
                if(tool.Entry!=null&&!await Verified(binary,hash,token))
                    throw new InvalidDataException("The import tool failed verification. Try again.");
                token.ThrowIfCancellationRequested();
                File.Move(binary,target,true);
            }
            finally
            {
                File.Delete(temporary);
                File.Delete(temporary+".unpacked");
            }
        }
    }
}
