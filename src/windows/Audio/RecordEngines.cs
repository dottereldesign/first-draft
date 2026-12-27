using System.IO.Compression;
using System.Text.Json;

namespace MusicLab;

public sealed class RecordEngines
{
    readonly string root;
    readonly JsonElement manifest;
    public RecordEngines(string? root=null,string? manifestPath=null)
    {
        this.root=root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","RecordEngines");
        using var doc=JsonDocument.Parse(File.ReadAllText(manifestPath??Path.Combine(AppContext.BaseDirectory,"assets","record-engines.json")));manifest=doc.RootElement.Clone();
    }
    public string Revision(string kind)=>manifest.GetProperty(kind).GetProperty("revision").GetString()!;
    public string DirectoryFor(string kind)=>Path.Combine(root,kind+"-"+Revision(kind));
    public bool Installed(string kind)=>File.Exists(Path.Combine(DirectoryFor(kind),"ready.json"));
    public async Task Install(string kind,AudioJobs jobs,Action<string> progress,CancellationToken token)
    {
        if(kind is not ("whisper" or "pitch"))throw new InvalidDataException("Unknown audio engine.");
        if(Installed(kind))return;
        var spec=manifest.GetProperty(kind);string target=DirectoryFor(kind),stage=target+".install-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(stage);
        string S(string name)=>spec.GetProperty(name).GetString()!;
        try
        {
            if(kind=="whisper")
            {
                progress("Downloading local transcription engine (about 150 MB)…");
                string zip=Path.Combine(stage,"runtime.zip");await Download(S("url"),S("hash"),zip,token);ZipFile.ExtractToDirectory(zip,stage);
                await Download(S("modelUrl"),S("modelHash"),Path.Combine(stage,"ggml-base.bin"),token);
                if(!File.Exists(Path.Combine(stage,"Release","whisper-cli.exe")))throw new InvalidDataException("The transcription runtime is incomplete.");
            }
            else
            {
                progress("Downloading the private MIDI engine…");string zip=Path.Combine(stage,"python.zip");await Download(S("pythonUrl"),S("pythonHash"),zip,token);ZipFile.ExtractToDirectory(zip,stage);
                string site=Path.Combine(stage,"Lib","site-packages");Directory.CreateDirectory(site);
                string pip=Path.Combine(stage,"pip.whl");await Download(S("pipUrl"),S("pipHash"),pip,token);ZipFile.ExtractToDirectory(pip,site);
                await File.WriteAllTextAsync(Path.Combine(stage,"python310._pth"),"python310.zip\n.\nLib/site-packages\nimport site\n",token);
                string wheels=Path.Combine(stage,"wheels");Directory.CreateDirectory(wheels);var requirements=new List<string>();
                foreach(var item in spec.GetProperty("files").EnumerateArray())
                {
                    string name=item.GetProperty("name").GetString()!,hash=item.GetProperty("hash").GetString()!;
                    if(Path.GetFileName(name)!=name)throw new InvalidDataException("Invalid engine package name.");
                    progress("Downloading "+item.GetProperty("package").GetString()+"…");
                    await Download(item.GetProperty("url").GetString()!,hash,Path.Combine(wheels,name),token);
                    requirements.Add(item.GetProperty("package").GetString()+"=="+item.GetProperty("version").GetString()+" --hash=sha256:"+hash);
                }
                string requirementsPath=Path.Combine(stage,"requirements.txt");await File.WriteAllLinesAsync(requirementsPath,requirements,token);
                progress("Preparing the local MIDI engine…");await jobs.Run(Path.Combine(stage,"python.exe"),["-m","pip","install","--no-index","--only-binary=:all:","--find-links",wheels,"--require-hashes","-r",requirementsPath,"--no-warn-script-location"],stage,token);
                await jobs.Run(Path.Combine(stage,"python.exe"),["-c","from basic_pitch.inference import predict; import onnxruntime"],stage,token);
            }
            token.ThrowIfCancellationRequested();await File.WriteAllTextAsync(Path.Combine(stage,"ready.json"),spec.GetRawText(),token);
            Directory.CreateDirectory(root);if(Directory.Exists(target))throw new IOException("An engine installation already exists. Retry after checking its status.");Directory.Move(stage,target);
        }
        finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
    async Task Download(string url,string hash,string destination,CancellationToken token)
    {
        string cache=Path.Combine(root,"downloads",hash);Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        if(File.Exists(cache)&&DerivedAudio.Hash(cache).Equals(hash,StringComparison.OrdinalIgnoreCase)){File.Copy(cache,destination);return;}
        using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(10)};using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        string partial=destination+".partial";await using(var input=await response.Content.ReadAsStreamAsync(token))await using(var output=File.Create(partial))await input.CopyToAsync(output,token);
        if(!DerivedAudio.Hash(partial).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("The audio-engine download failed verification.");File.Move(partial,destination);File.Copy(destination,cache,true);
    }
}
