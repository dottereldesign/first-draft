using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using NAudio.Wave;

namespace MusicLab;

public sealed class StemEngine
{
    const string PythonUrl="https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip";
    const string PythonHash="009D6BF7E3B2DDCA3D784FA09F90FE54336D5B60F0E0F305C37F400BF83CFD3B";
    const string PipUrl="https://bootstrap.pypa.io/get-pip.py";
    const string PipHash="FB24E693BAB954209A063D90953621412CCAD4A500905A726286E038F508DDF6";
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","StemEngine");
    public string Python=>Path.Combine(root,"python.exe");
    public bool Installed=>File.Exists(Path.Combine(root,"ready-v1"))&&File.Exists(Python);
    public string Root=>root;

    public async Task Install(Action<string> progress,CancellationToken token=default)
    {
        if(Installed)return;Directory.CreateDirectory(root);string downloads=Path.Combine(root,"downloads");Directory.CreateDirectory(downloads);
        string pythonZip=Path.Combine(downloads,"python-3.11.9.zip"),getPip=Path.Combine(downloads,"get-pip.py");
        progress("Downloading the private stem engine…");await Download(PythonUrl,pythonZip,PythonHash,token);await Download(PipUrl,getPip,PipHash,token);
        progress("Preparing Python…");
        foreach(var item in Directory.EnumerateFileSystemEntries(root).Where(x=>Path.GetFileName(x)!="downloads"))try{if(Directory.Exists(item))Directory.Delete(item,true);else File.Delete(item);}catch{}
        ZipFile.ExtractToDirectory(pythonZip,root,true);
        string pth=Directory.GetFiles(root,"python*._pth").Single();var lines=File.ReadAllLines(pth).Where(x=>!string.Equals(x.Trim(),"#import site",StringComparison.OrdinalIgnoreCase)).ToList();if(!lines.Any(x=>x.Trim()=="import site"))lines.Add("import site");File.WriteAllLines(pth,lines);
        progress("Installing the CPU audio engine…");await Run(Python,[getPip,"--no-warn-script-location"],root,null,token);
        await Run(Python,["-m","pip","install","--disable-pip-version-check","--no-warn-script-location","--index-url","https://download.pytorch.org/whl/cpu","torch==2.7.1","torchaudio==2.7.1"],root,progress,token);
        await Run(Python,["-m","pip","install","--disable-pip-version-check","--no-warn-script-location","numpy<2","demucs==4.0.1","soundfile==0.13.1"],root,progress,token);
        await File.WriteAllTextAsync(Path.Combine(root,"ready-v1"),DateTime.UtcNow.ToString("O"),token);progress("Stem engine ready.");
    }

    public async Task<InspirationStemSet> Separate(LibraryStore store,InspirationSong song,string mode,Action<string> progress,CancellationToken token=default)
    {
        if(!Installed)throw new InvalidOperationException("Install the stem engine first.");if(string.IsNullOrWhiteSpace(song.AudioFile))throw new InvalidOperationException("Attach audio before separating stems.");
        mode=mode=="detailed"?"detailed":"clean";string model=mode=="detailed"?"htdemucs_6s":"htdemucs",job=Guid.NewGuid().ToString("N"),work=Path.Combine(root,"jobs",job),input=Path.Combine(work,"source.wav"),output=Path.Combine(work,"output");Directory.CreateDirectory(work);
        try
        {
            progress(mode=="detailed"?"Separating six detailed stems…":"Separating four clean stems…");
            await Task.Run(()=>WriteInputWav(AudioData.Load(store.PathFor(song.AudioFile)),input),token);
            var env=new Dictionary<string,string>{{"TORCH_HOME",Path.Combine(root,"models")},{"PYTHONUTF8","1"}};
            await Run(Python,["-m","demucs","-d","cpu","-j","2","--float32","-n",model,"-o",output,input],work,progress,token,env);
            string result=Path.Combine(output,model,"source"),cache=store.PathFor($"inspo/{song.Id}/stems/{mode}"),pending=cache+"."+job+".pending";Directory.CreateDirectory(pending);
            string[] names=mode=="detailed"?["vocals","drums","bass","other","guitar","piano"]:["vocals","drums","bass","other"];
            var set=new InspirationStemSet{Mode=mode,Model=model};
            foreach(string name in names)
            {
                string source=Path.Combine(result,name+".wav");if(!File.Exists(source))throw new InvalidDataException($"The engine did not create the {name} stem.");
                string destination=Path.Combine(pending,name+".wav");File.Copy(source,destination,true);var audio=AudioData.Load(destination);
                if(Math.Abs(audio.Duration-song.AudioDuration)>.25)throw new InvalidDataException("The separated stems did not stay aligned with the original audio.");
                var waveform=audio.Waveform(1800);
                set.Stems.Add(new(){Name=name,File=$"inspo/{song.Id}/stems/{mode}/{name}.wav",Size=new FileInfo(destination).Length,Duration=audio.Duration,Peaks=[..waveform.Peaks],Spectrum=waveform.Spectrum});
            }
            var previousSets=Json.Clone(song.StemSets);string previousCache=cache+"."+job+".previous";
            try
            {
                if(Directory.Exists(cache))Directory.Move(cache,previousCache);Directory.Move(pending,cache);song.StemSets.RemoveAll(x=>x.Mode==mode);song.StemSets.Add(set);store.Save();
                try{if(Directory.Exists(previousCache))Directory.Delete(previousCache,true);}catch{}progress("Stems ready.");return set;
            }
            catch
            {
                song.StemSets=previousSets;try{if(Directory.Exists(cache))Directory.Delete(cache,true);if(Directory.Exists(previousCache))Directory.Move(previousCache,cache);}catch{}throw;
            }
        }
        finally{try{if(Directory.Exists(work))Directory.Delete(work,true);}catch{}}
    }

    static async Task Download(string url,string destination,string expected,CancellationToken token)
    {
        if(File.Exists(destination)&&Hash(destination)==expected)return;string partial=destination+".partial";using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(30)};using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();await using(var input=await response.Content.ReadAsStreamAsync(token))await using(var output=new FileStream(partial,FileMode.Create,FileAccess.Write,FileShare.None,65536,true))await input.CopyToAsync(output,token);if(Hash(partial)!=expected){File.Delete(partial);throw new InvalidDataException("A stem-engine download failed its security check.");}File.Move(partial,destination,true);
    }
    static string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
    static async Task Run(string file,IEnumerable<string> args,string directory,Action<string>? progress,CancellationToken token,Dictionary<string,string>? environment=null)
    {
        var start=new ProcessStartInfo(file){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in args)start.ArgumentList.Add(arg);if(environment!=null)foreach(var item in environment)start.Environment[item.Key]=item.Value;
        using var process=Process.Start(start)??throw new InvalidOperationException("The stem engine could not start.");string tail="";
        async Task Read(StreamReader reader){while(await reader.ReadLineAsync(token) is { } line){tail=(tail+'\n'+line);if(tail.Length>8000)tail=tail[^8000..];if(line.Contains('%')||line.Contains("Separated",StringComparison.OrdinalIgnoreCase)||line.Contains("Installing",StringComparison.OrdinalIgnoreCase))progress?.Invoke(line.Trim());}}
        var reads=Task.WhenAll(Read(process.StandardOutput),Read(process.StandardError));await process.WaitForExitAsync(token);await reads;if(process.ExitCode!=0)throw new InvalidOperationException("Stem engine failed. "+tail.Trim().Split('\n').LastOrDefault());
    }
    static void WriteInputWav(AudioData audio,string path)
    {
        var format=WaveFormat.CreateIeeeFloatWaveFormat(audio.Rate,audio.Channels);using var writer=new WaveFileWriter(path,format);writer.WriteSamples(audio.Samples,0,audio.Samples.Length);
    }
}

public static class StemMixing
{
    public static AudioData Render(LibraryStore store,InspirationSong song,InspirationStemSet set,double start,double end,string? only=null)
    {
        start=Math.Clamp(start,0,song.AudioDuration);end=Math.Clamp(end,start,song.AudioDuration);if(end<=start+.01)throw new InvalidDataException("Choose a longer export range.");
        var active=set.Stems.Where(x=>only==null?(!x.Muted&&(set.Stems.All(s=>!s.Solo)||x.Solo)):x.Name.Equals(only,StringComparison.OrdinalIgnoreCase)).ToList();if(active.Count==0)throw new InvalidOperationException("Unmute at least one stem before exporting.");
        var sources=active.Select(x=>(Stem:x,Audio:AudioData.Load(store.PathFor(x.File)))).ToList();const int rate=48000,channels=2;int frames=(int)Math.Ceiling((end-start)*rate);var samples=new float[frames*channels];
        for(int frame=0;frame<frames;frame++)for(int channel=0;channel<channels;channel++){double time=start+frame/(double)rate,value=0;foreach(var source in sources)value+=source.Audio.At(time,channel)*source.Stem.Gain;value*=set.MasterGain;samples[frame*2+channel]=(float)value;}
        return new AudioData(samples,rate,channels);
    }
    public static void WriteWav(AudioData audio,string path){using var writer=new WaveFileWriter(path,WaveFormat.CreateIeeeFloatWaveFormat(audio.Rate,audio.Channels));writer.WriteSamples(audio.Samples,0,audio.Samples.Length);}
}
