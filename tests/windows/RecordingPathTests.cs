using NAudio.CoreAudioApi;

namespace MusicLab;

// Exercise the packet boundary that Windows uses. Only the endpoints and the
// wall clock are simulated. Keep the punch buffer, mixer, WAV writer, device
// check, and timing calculations in the path under test.
internal static class RecordingPathTests
{
    const int Rate=48_000,Frames=480;
    const long Zero=100_000_000,Period=100_000,Queue=400_000;
    public static void Run(string root,Action<bool,string> check)
    {
        // The Windows shared stream delivers 480 frames per 10 ms even when
        // the attached headset's device position increments by just 160.
        int measured=Probe(check);
        ReplayAlignment(root,measured,check);
        WaveformLoop(root,check);
        Verse(root,check,false,160);
        Verse(root,check,true,160);
        Verse(root,check,true,480);
        Verse(root,check,true,960);
        VerifyGuardrails(root,check);
    }

    static void WaveformLoop(string root,Action<bool,string> check)
    {
        long now=Zero;
        using var engine=new AudioEngine(Rate,Rate,()=>now);
        var beat=new AudioData(Enumerable.Range(0,44_100*3).Select(n=>(float)(.15+.04*Math.Sin(.02*n))).ToArray(),44_100,1);
        var vocal=new AudioData(Enumerable.Range(0,Rate).Select(n=>(float)(.22+.06*Math.Cos(.031*n))).ToArray(),Rate,1);
        var take=new Take{File="voice",Start=.125,Duration=1,TrimStart=.125,TrimEnd=.5,Included=false,Gain=1};
        var other=new Take{File="other",Duration=1,TrimEnd=1,Included=true,Gain=1};
        var project=new Project{BeatFile="beat",Duration=3,BeatGain=1,VocalGain=1,Anchor=2,Loop=true,LoopStart=1,LoopEnd=2,Takes=[other,take]};
        AudioData Load(string file)=>file=="beat"?beat:vocal;
        var range=PlaybackMix.Range(project,take,includeTail:false);
        var wet=Json.Clone(take);wet.Effects.Preset="spacey";
        check(range==(.25,.625)&&PlaybackMix.Range(project,wet,includeTail:false)==range&&PlaybackMix.Range(project,wet).End>range.End,
            "Waveform loops match both visible trim points even with a long effect tail");
        var mix=PlaybackMix.Build(project,Load,"take",take);
        engine.Play(mix,range.Start,range.End,true);
        var output=new float[Frames*2];var input=new float[Frames];
        bool aligned=true;
        // A 375 ms clip wraps inside alternating 10 ms output packets.
        for(int i=0;i<180;i++)
        {
            now=Zero+i*Period;
            if(i==160)engine.PreparePunch(71);
            engine.RenderPacket(output,Frames,2,now+Queue,now);
            for(int j=0;j<Frames;j++)
            {
                double t=.25+(i*Frames+j)%18_000/(double)Rate;
                float expected=beat.At(t,0)+vocal.At(t-take.Start,0);
                aligned&=Math.Abs(output[2*j]-expected)<.00001&&output[2*j]==output[2*j+1];
            }
            engine.ProcessCapture(input,Frames,now,false,AudioClientBufferFlags.None,i*160);
        }
        check(aligned&&engine.ReadTransport().Loop==new AudioEngine.LoopRegion(.25,.625)&&project.Anchor==2&&
            project.Loop&&project.LoopStart==1&&project.LoopEnd==2&&!take.Included&&other.Included,
            "Repeated waveform playback wraps only the selected take and beat together without changing the song");
        now=Zero+180*Period;
        var song=PlaybackMix.Build(project,Load,"beat");
        var punch=new Take();
        engine.Begin(punch,Path.Combine(root,"take-loop-punch.wav"),song,0,followPlayback:true,requirePlayback:true,pressToken:71);
        for(int i=180;i<215;i++)
        {
            now=Zero+i*Period;
            engine.RenderPacket(output,Frames,2,now+Queue,now);
            engine.ProcessCapture(input,Frames,now,false,AudioClientBufferFlags.None,i*160);
        }
        now=Zero+215*Period;
        check(engine.ReadTransport().Loop==null&&Math.Abs(punch.Anchor-.31)<1e-7&&engine.Position>.625&&engine.IsRecording,
            "Holding Space leaves the waveform loop at key-down and records beyond its former end");
        engine.RequestEnd();
        var saved=engine.End().GetAwaiter().GetResult()!;
        check(!saved.TimingWarning&&Math.Abs(saved.Start-.31)<1e-7,"The recorded punch stays aligned after multiple waveform wraps");

        engine.Play(mix,range.Start,range.End,true);
        engine.RenderPacket(output,Frames,2,now,now);
        now+=Period;engine.Pause();
        var paused=engine.ReadTransport();
        now+=10_000_000;
        engine.RenderPacket(output,Frames,2,now,now);
        check(!paused.Playing&&paused.Loop==new AudioEngine.LoopRegion(.25,.625)&&paused.PausedAt==.26&&
            engine.PausedAt==paused.PausedAt&&output.All(sample=>sample==0),
            "Pause keeps the take loop and its audible position while the device clock advances");
        engine.Refresh(song);
        bool resumed=engine.Resume();
        engine.RenderPacket(output,Frames,2,now,now);
        check(resumed&&engine.PausedAt==null&&engine.ReadTransport().Loop==paused.Loop&&
            Math.Abs(output[0]-beat.At(.26,0))<.00001&&Math.Abs(output[2]-beat.At(.26+1d/Rate,0))<.00001,
            "Resuming uses the paused sample and the latest mix without losing the take boundaries");
        engine.Pause();engine.Stop();
        check(!engine.Resume()&&engine.ReadTransport().Loop==null&&engine.PausedAt==null,
            "Stop clears both the saved playback and its paused position");
    }

    static void Verse(string root,Action<bool,string> check,bool live,int step)
    {
        long now=Zero;
        using var engine=new AudioEngine(Rate,Rate,()=>now);
        var beat=new AudioData(new float[44_100*12],44_100,1);
        var mix=new MixSnapshot(beat,1,[],1);
        var take=new Take();
        string path=Path.Combine(root,$"capture-{step}-{live}.wav");
        const int packets=900;
        int press=live?107:0, offset=live?Frames/2:0;
        var source=new float[(press+packets+1)*Frames];
        for(int i=0;i<source.Length;i++)source[i]=((i*37)%1777-888)/2048f;
        var input=new float[Frames];var output=new float[Frames*2];
        if(live)engine.Play(mix,0,beat.Duration);
        else engine.Begin(take,path,mix,0);
        for(int i=0;i<=press+packets;i++)
        {
            long first=Zero+i*Period;
            now=first;
            engine.RenderPacket(output,Frames,2,first+Queue,now);
            if(live&&i==press){now+=Period/2;engine.PreparePunch(15);}
            if(live&&i==press+20)
            {
                now+=Period/2;
                engine.Begin(take,path,mix,0,followPlayback:true,requirePlayback:true,pressToken:15);
            }
            if(i==press+packets){now+=live?Period/2:0;engine.RequestEnd();}
            Array.Copy(source,i*Frames,input,0,Frames);
            now=first+Period;
            engine.ProcessCapture(input,Frames,first,false,AudioClientBufferFlags.None,1_000_000L+i*step);
            if(i%32==0)Thread.Sleep(1); // Allow the real disk writer to drain.
        }
        var saved=engine.End().GetAwaiter().GetResult()!;
        var wav=AudioData.Load(path);
        string mode=live?"live punch":"start from rest";
        check(wav.Rate==Rate&&wav.Samples.AsSpan().SequenceEqual(source.AsSpan(press*Frames+offset,packets*Frames)),
            $"Nine seconds of {mode} at {step*100} Hz device clock retain all 432000 samples in order (got {wav.Samples.Length})");
        check(!saved.TimingWarning&&engine.ReadTransport().InputGaps==0&&
            Math.Abs(saved.Start-((press*Frames+offset)/(double)Rate-.04))<1e-7,
            $"{mode} at {step*100} Hz device clock starts at the captured frame against the queued beat");
    }

    static void VerifyGuardrails(string root,Action<bool,string> check)
    {
        long now=Zero;
        using var engine=new AudioEngine(Rate,Rate,()=>now);
        var mix=new MixSnapshot(new AudioData(new float[Rate*4],Rate,1),1,[],1);
        var input=Enumerable.Repeat(.2f,Frames).ToArray();var output=new float[Frames*2];
        void Packet(int n)
        {
            now=Zero+n*Period;
            engine.RenderPacket(output,Frames,2,now+Queue,now);
            engine.ProcessCapture(input,Frames,now,false,AudioClientBufferFlags.None,n*160);
        }
        engine.Play(mix,0,4);
        Packet(0);engine.PreparePunch(1);
        for(int n=1;n<10;n++)Packet(n);
        engine.CancelPunch(1);
        check(!engine.IsRecording&&engine.IsPlaying,"Cancelling a Space tap does not create a take or interrupt the running mix");
        string path=Path.Combine(root,"capture-underrun.wav");
        // Force a real missing block without a driver flag. The recorder must
        // preserve all available frames and surface the duration discrepancy.
        engine.Begin(new Take(),path,mix,0,followPlayback:true);
        for(int n=10;n<30;n++)Packet(n);
        for(int n=50;n<60;n++)Packet(n);
        now=Zero+60*Period;
        engine.RequestEnd();
        var saved=engine.End().GetAwaiter().GetResult()!;
        check(saved.TimingWarning&&engine.LastDurationMismatch&&AudioData.Load(path).Samples.Length==30*Frames,
            "The duration check detects silent loss even when the driver raises no warning, keeping all delivered audio");
    }

    static void ReplayAlignment(string root,int correction,Action<bool,string> check)
    {
        long now=Zero;
        using var engine=new AudioEngine(Rate,Rate,()=>now);
        // Capture a delayed copy of the actual output. The beat is deliberately
        // at a different sample rate. Punch in between two packet boundaries.
        var clicks=new float[44_100*12];
        for(int n=1;n<12;n++)clicks[n*44_100]=.25f;
        var beat=new AudioData(clicks,44_100,1);
        var mix=new MixSnapshot(beat,1,[],1);
        string path=Path.Combine(root,"captured-clicks.wav");
        var take=new Take{File=path,Included=true,Gain=1};
        var output=new float[Frames*2];var input=new float[Frames];
        var heard=new float[12*Rate];
        engine.Play(mix,0,beat.Duration);
        for(int i=0;i<=1035;i++)
        {
            long first=Zero+i*Period;
            now=first;
            engine.RenderPacket(output,Frames,2,first+Queue,now);
            for(int j=0;j<Frames;j++)heard[i*Frames+j+Rate*77/1000]=output[j*2];
            if(i==135){now+=Period/2;engine.PreparePunch(16);}
            if(i==155)
            {
                now+=Period/2;
                engine.Begin(take,path,mix,correction,followPlayback:true,requirePlayback:true,pressToken:16);
            }
            if(i==1035){now+=Period/2;engine.RequestEnd();}
            Array.Copy(heard,i*Frames,input,0,Frames);
            now=first+Period;
            engine.ProcessCapture(input,Frames,first,false,AudioClientBufferFlags.None,i*160);
            if(i%32==0)Thread.Sleep(1);
        }
        var saved=engine.End().GetAwaiter().GetResult()!;
        var audio=AudioData.Load(path);
        saved.Duration=saved.TrimEnd=audio.Duration;
        var song=new Project{BeatFile="beat",Duration=beat.Duration,BeatGain=1,VocalGain=1,Takes=[saved]};
        var replay=PlaybackMix.SongSection(song,saved,file=>file=="beat"?beat:audio);
        engine.Play(replay.Mix,replay.Start,replay.End);
        int startFrame=(int)Math.Round(replay.Start*Rate);
        int aligned=0;
        for(int i=0;i<900;i++)
        {
            engine.RenderPacket(output,Frames,2,now+Queue,now);
            for(int j=0;j<Frames;j++)
            {
                int frame=startFrame+i*Frames+j;
                if(frame%Rate==0&&Math.Abs(output[j*2]-.5f)<.00001f)aligned++;
            }
            now+=Period;
        }
        check(aligned==9&&!saved.TimingWarning,
            $"Calibrated 48 kHz take and 44.1 kHz beat coincide on {aligned}/9 replay clicks after saving and reloading");
    }

    static int Probe(Action<bool,string> check)
    {
        long now=Zero;
        using var engine=new AudioEngine(Rate,Rate,()=>now);
        var measuring=engine.MeasureTimingAsync(CancellationToken.None);
        var heard=new float[Frames*300];var input=new float[Frames];var output=new float[Frames*2];
        for(int i=0;i<280;i++)
        {
            now=Zero+i*Period;
            engine.RenderPacket(output,Frames,2,now+Queue,now);
            for(int j=0;j<Frames;j++)heard[i*Frames+j+Rate*77/1000]=output[j*2]; // 40 ms queue + 37 ms path
            Array.Copy(heard,i*Frames,input,0,Frames);
            engine.ProcessCapture(input,Frames,now,false,AudioClientBufferFlags.None,i*160);
        }
        var result=measuring.GetAwaiter().GetResult();
        check(result.Reliable&&result.Matches==4&&Math.Abs(result.DelayMs-37)<.2&&!engine.IsPlaying&&!engine.IsRecording,
            "Settings checks all four rendered chirps across the 16 kHz counter / 48 kHz stream and isolates a 37 ms delay");
        return (int)Math.Round(result.DelayMs);
    }
}
