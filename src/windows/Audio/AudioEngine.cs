using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MusicLab;

// Render and capture packets share Windows' QPC timebase. Musical positions never depend on UI timer ticks.
public sealed partial class AudioEngine : IDisposable
{
    readonly object gate = new();
    volatile bool running = true;
    Thread? outputThread, inputThread;
    readonly ManualResetEventSlim outputReady = new(), inputReady = new();
    volatile string? inputError,outputError;
    public string? Error => inputError??outputError;
    volatile bool inputAvailable,outputAvailable;
    public bool OutputReady { get=>outputAvailable; private set=>outputAvailable=value; }
    public bool InputReady { get=>inputAvailable; private set=>inputAvailable=value; }
    public float Meter { get; private set; }
    int inputGaps,invalidTimestamps,outputGaps,recoveredFrames,peakQueue,clockResets;
    public bool LastWriteInterrupted { get; private set; }
    public object Health()
    {
        lock(gate)return new {
            inputReady=InputReady,outputReady=OutputReady,inputRate,outputRate,deviceCounterHz,deliveredHz,
            inputGaps,invalidTimestamps,outputGaps,recoveredFrames,clockResets,
            latencyMs=Math.Round(LastRenderLatencyMs,1),writeQueue=recording?.Writer.Queued??0,
            peakQueue=Math.Max(peakQueue,recording?.Writer.HighWater??0),lastWriteInterrupted=LastWriteInterrupted,
            monitor=Monitor,recentArmed=recent.Armed,outputMuted,lastLeadMs,clockCorrections,lastClockShiftMs,
            lastTakeElapsedMs,lastTakeAudioMs,lastDurationMismatch=LastDurationMismatch
        };
    }
    public bool Monitor { get; set; }
    volatile bool outputMuted;
    // Keep the transport clock running while First Draft Pocket routes the instrumental
    // to a phone, without also playing the native Windows mix.
    public bool OutputMuted { get=>outputMuted; set=>outputMuted=value; }
    readonly Queue<float> monitorSamples = new();
    int inputRate=48000,outputRate=48000;
    double monitorPhase; float monitorValue;
    Playback? playback;
    double? pausedAt;
    Playback? pausedPlayback;
    public double? PausedAt { get { lock(gate)return pausedAt; } }
    PendingPunch? pendingPunch;
    double lastLeadMs,lastClockShiftMs;
    int clockCorrections;
    double lastTakeElapsedMs,lastTakeAudioMs;
    public bool LastDurationMismatch { get; private set; }
    CaptureSession? recording;
    readonly RecentAudio recent=new();
    double recentOffset;
    public bool RecentArmed { get { lock(gate)return recent.Armed; } }
    public void ArmRecent(bool armed,double offsetMs=0,int seconds=10){lock(gate){recent.Arm(armed,inputRate,seconds);recentOffset=offsetMs/1000;}}
    public RecentSnapshot KeepRecent(){lock(gate)return recent.Take(Timestamp);}
    public void CommitRecent(RecentSnapshot snapshot){lock(gate)recent.Commit(snapshot);}
    public void ClearRecent(){lock(gate)recent.Clear();}
    internal readonly record struct LoopRegion(double Start,double End);
    internal readonly record struct TransportState(bool Playing,bool Recording,double Position,double? PausedAt,bool Armed,int InputGaps,int OutputGaps,int BadStamps,LoopRegion? Loop);
    internal TransportState ReadTransport()
    {
        lock(gate)return new(playback!=null&&timingCapture==null,recording!=null,timingCapture==null?playback?.PositionAt(Timestamp)??lastPosition:lastPosition,pausedAt,recent.Armed,inputGaps,outputGaps,invalidTimestamps,
            (playback??pausedPlayback) is {Loop:true} loop?new LoopRegion(loop.Start,loop.End):null);
    }
    public bool IsRecording { get { lock(gate) return recording != null; } }
    public bool IsPlaying { get { lock(gate) return playback != null; } }
    public double Position { get { lock(gate) return playback?.PositionAt(Timestamp) ?? lastPosition; } }
    double lastPosition;
    public double LastRenderLatencyMs { get; private set; }
    public static long Now => (long)(Stopwatch.GetTimestamp() * (10_000_000d/Stopwatch.Frequency));
    internal sealed class Playback(MixSnapshot mix, double start, double end, bool loop)
    {
        public MixSnapshot Mix=mix;
        public double Start=start, End=end;
        public bool Loop=loop;
        public long Frames, Qpc, PressToken;
        double? resumePoint;
        PlaybackClock clock;
        public long LastGapQpc;
        public void ResumeAt(double position,int sampleRate)
        {
            resumePoint=Math.Clamp(position,Start,Math.Max(Start,End-.001));
            Frames=(long)Math.Round((resumePoint.Value-Start)*sampleRate);
        }
        public void StartOutput(long packetQpc,int rate)
        {
            // Keep the original loop boundaries when resuming partway through.
            Qpc=packetQpc-(long)Math.Round(Frames*1e7/rate);
        }
        internal long SyncOutput(long packetQpc,int frames,int rate,bool capturing)
        {
            long shift=clock.Observe(packetQpc,frames,rate);
            if(shift==0)return 0;
            // Before a punch, follow the position the listener actually hears.
            // Once capture starts the microphone owns the timeline. Catch up
            // after a stall instead of placing the rest of the verse late.
            if(capturing&&!Loop)
                Frames=Math.Max(0,Frames+(long)Math.Round(shift*rate/1e7));
            else Qpc+=shift;
            return shift;
        }
        public double Position => PositionAt(Now);
        public double PositionAt(long now) => Qpc==0 ? resumePoint??Start : Loop && End>Start ? Start+Math.Max(0,(now-Qpc)/1e7)%(End-Start) : Math.Min(End,Start+Math.Max(0,(now-Qpc)/1e7));
        public (double Anchor,long BeatQpc) PunchIn(MixSnapshot mix,long now,int sampleRate)
        {
            var anchor=PositionAt(now);
            if(mix.Duration-anchor<.005)throw new InvalidOperationException("The instrumental has ended. Choose an earlier point to record.");
            var beatQpc=Qpc==0?0:Math.Max(now,Qpc);
            if(Loop && Qpc!=0 && now>=Qpc)
            {
                // Leave rehearsal at the audible cycle, preserving frames already queued for output.
                if(Start+Frames/(double)sampleRate<anchor)Frames+=(long)Math.Ceiling((End-Start)*sampleRate);
                Qpc=now-(long)Math.Round((anchor-Start)*1e7);
            }
            Mix=mix;End=mix.Duration;Loop=false;
            return (anchor,beatQpc);
        }
    }
    sealed class CaptureSession(Take take, TakeWriter writer, long startQpc, double offsetMs)
    {
        public Take Take=take;
        public TakeWriter Writer=writer;
        public CaptureTimeline Timeline;
        public long FirstQpc=>Timeline.FirstQpc;
        public long StartQpc=startQpc, EndQpc=long.MaxValue, BeatQpc, LastQpc, Frames;
        public double OffsetMs=offsetMs;
        public bool TimingWarning;
    }
    readonly Func<long>? clockSource;
    long Timestamp=>clockSource?.Invoke()??Now;

    // Offline packet source for deterministic tests. No Windows endpoints are opened.
    internal AudioEngine(int inputRate,int outputRate,Func<long> clockSource)
    {
        this.inputRate=inputRate;this.outputRate=outputRate;this.clockSource=clockSource;
        InputReady=OutputReady=true;
    }
    public AudioEngine(string? inputId,string? outputId,bool loopback=false)
    {
        outputThread=new Thread(()=>Render(outputId)) { IsBackground=true, Name="First Draft output", Priority=ThreadPriority.AboveNormal };
        inputThread=new Thread(()=>Capture(inputId,loopback)) { IsBackground=true, Name="First Draft microphone", Priority=ThreadPriority.AboveNormal };
        outputThread.Start(); inputThread.Start();
    }
    public async Task WaitReady() => await Task.Run(()=>{outputReady.Wait(4000);inputReady.Wait(4000);});
    public static object Devices()
    {
        using var en=new MMDeviceEnumerator();
        object[] Get(DataFlow flow)=>en.EnumerateAudioEndPoints(flow,DeviceState.Active).Select(d=>{using(d)return (object)new {id=d.ID,name=d.FriendlyName};}).ToArray();
        string? Default(DataFlow flow) { try { using var d=en.GetDefaultAudioEndpoint(flow,Role.Multimedia);return d.ID; } catch{return null;} }
        return new {inputs=Get(DataFlow.Capture),outputs=Get(DataFlow.Render),defaultInput=Default(DataFlow.Capture),defaultOutput=Default(DataFlow.Render)};
    }
    public void PreparePunch(long token)
    {
        if(token<=0||!InputReady||!OutputReady)return;
        lock(gate)
        {
            if(recording!=null||playback==null||timingCapture!=null)return;
            pendingPunch??=new PendingPunch(inputRate);
            pendingPunch.Start(token,Timestamp);
            playback.PressToken=token;
        }
    }
    public void CancelPunch(long token=0)
    {
        lock(gate)if(token==0||pendingPunch?.Token==token)pendingPunch?.Clear();
    }
    public void Play(MixSnapshot mix,double start,double end,bool loop=false)
    {
        if(!OutputReady)throw new InvalidOperationException(Error??"Select an available output device.");
        lock(gate)
        {
            pendingPunch?.Clear();recent.Clear();
            playback=new Playback(mix,Math.Max(0,start),Math.Min(mix.Duration,end),loop);
            pausedAt=null;pausedPlayback=null;
        }
    }
    public void Pause()
    {
        lock(gate)
        {
            if(recording!=null||playback==null)return;
            pendingPunch?.Clear();lastPosition=playback.PositionAt(Timestamp);pausedAt=lastPosition;
            recent.Stop(Timestamp);pausedPlayback=playback;playback=null;
        }
    }
    // A take, writing reference, or automatic replay can have its own end
    // point and loop. Keep those boundaries, but start a fresh device clock.
    public bool Resume()
    {
        lock(gate)
        {
            if(pausedPlayback is not { } old||pausedAt is not double point||recording!=null)return false;
            if(!OutputReady)throw new InvalidOperationException(Error??"Select an available output device.");
            pendingPunch?.Clear();recent.Clear();
            playback=new Playback(old.Mix,old.Start,old.End,old.Loop);
            playback.ResumeAt(point,outputRate);
            pausedPlayback=null;pausedAt=null;
            return true;
        }
    }
    public void Stop()
    {
        lock(gate)
        {
            pendingPunch?.Clear();lastPosition=playback?.PositionAt(Timestamp)??lastPosition;
            recent.Stop(Timestamp);playback=pausedPlayback=null;pausedAt=null;
        }
    }
    public void ResetPosition(double position=0) { lock(gate) {pendingPunch?.Clear();playback=pausedPlayback=null;pausedAt=null;recent.Clear();lastPosition=Math.Max(0,position);} }
    public bool Begin(Take take,string path,MixSnapshot mix,double offsetMs,bool followPlayback=false,bool requirePlayback=false,Action<Take>? journal=null,long pressToken=0)
    {
        if(!InputReady || !OutputReady) throw new InvalidOperationException(Error ?? "Microphone or output is not ready. Choose an available device.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var writer=new TakeWriter(path,inputRate);
        bool adopted=false;
        try
        {
            Playback? continuing=null;long beatQpc=0,pressed=0;
            lock(gate)
            {
                if(recording!=null)throw new InvalidOperationException("The previous take is still saving.");
                if(requirePlayback && playback==null)throw new InvalidOperationException("Playback ended before recording could begin. Choose an earlier point.");
                if(take.RecordingLoop is { } loop)
                {
                    // Match the exact number of frames rendered by the output loop.
                    long frames=(long)Math.Ceiling((loop.End-loop.Start)*outputRate);
                    take.RecordingLoop=loop with {Period=frames/(double)outputRate};
                    if(playback is {Loop:true} active && active.Start==loop.Start && active.End==loop.End)
                    {
                        continuing=active;
                        long now=Timestamp;
                        take.Anchor=take.Start=active.PositionAt(now);
                        beatQpc=active.Qpc==0?0:Math.Max(active.Qpc,now);
                        active.Mix=mix;
                    }
                    else take.Anchor=take.Start=loop.Start;
                }
                else if(followPlayback && playback!=null)
                {
                    continuing=playback;
                    long now=Timestamp;
                    double anchor=continuing.PositionAt(now);
                    if(continuing.PressToken==pressToken&&pendingPunch?.Matches(pressToken,now)==true)
                    {
                        // Do not join the end and start of two rehearsal cycles.
                        long keyDown=pendingPunch.Pressed;
                        double before=continuing.PositionAt(keyDown);
                        double elapsed=continuing.Qpc==0?0:Math.Max(0,now-Math.Max(keyDown,continuing.Qpc))/1e7;
                        if(Math.Abs(before+elapsed-anchor)<.0001)
                        {
                            pressed=keyDown;anchor=before;
                            beatQpc=continuing.Qpc==0?0:Math.Max(keyDown,continuing.Qpc);
                        }
                    }
                    var punch=continuing.PunchIn(mix,now,outputRate);
                    if(pressed==0)beatQpc=punch.BeatQpc;
                    take.Anchor=take.Start=anchor;
                }
            }
            // Persist the actual punch point before capture, without blocking the playing audio on a disk flush.
            journal?.Invoke(take);
            lock(gate)
            {
                if(!InputReady || !OutputReady)throw new InvalidOperationException(Error ?? "Microphone or output is no longer available.");
                if(recording!=null)throw new InvalidOperationException("The previous take is still saving.");
                if(continuing!=null && playback!=continuing)throw new InvalidOperationException("Playback ended before recording could begin. Choose an earlier point.");
                long start=Timestamp;
                recent.Clear();lastLeadMs=0;
                var session=new CaptureSession(take,writer,start,offsetMs);
                if(continuing!=null)session.BeatQpc=beatQpc!=0?beatQpc:continuing.Qpc;
                else if(take.RecordingLoop is { } region)playback=new Playback(mix,region.Start,region.End,true);
                else playback=new Playback(mix,take.Anchor,mix.Duration,false);
                if(pressed!=0&&pendingPunch?.Matches(pressToken,start)==true)
                {
                    session.StartQpc=pressed;
                    int samples=pendingPunch.Frames;
                    if(samples>0)
                    {
                        if(!writer.Append(pendingPunch.Samples,0,samples))throw new IOException("Could not save the start of this take.");
                        session.Frames=samples;
                        session.Timeline=pendingPunch.Timeline;
                        recoveredFrames+=pendingPunch.Silence;
                        lastLeadMs=Math.Round(samples*1000d/inputRate,1);
                    }
                }
                pendingPunch?.Clear();
                pausedAt=null;pausedPlayback=null;recording=session;adopted=true;
            }
            return continuing!=null;
        }
        finally
        {
            if(!adopted){CancelPunch(pressToken);try{writer.CompleteAsync().GetAwaiter().GetResult();}finally{File.Delete(path);}}
        }
    }
    public void RequestEnd()
    {
        lock(gate) { if(recording!=null) recording.EndQpc=Math.Min(recording.EndQpc,Timestamp); playback=null; }
    }
    public bool RequestEndForDeactivation()
    {
        lock(gate)
        {
            pendingPunch?.Clear();Monitor=false;
            if(recording==null)return false;
            recording.EndQpc=Math.Min(recording.EndQpc,Timestamp);
            playback=null;
            return true;
        }
    }
    public bool RecordingReachedEnd { get { lock(gate) return recording!=null && (recording.EndQpc!=long.MaxValue || !InputReady || !OutputReady || recording.Writer.Failed); } }
    public async Task<Take?> End()
    {
        lock(gate){if(recording!=null && recording.EndQpc==long.MaxValue)recording.EndQpc=Timestamp;playback=null;}
        // Let the next timestamped capture packet deliver the last few samples before releasing the key.
        for(int i=0;i<25;i++)
        {
            lock(gate) { if(recording==null || recording.LastQpc>=recording.EndQpc || !InputReady) break; }
            await Task.Delay(10);
        }
        CaptureSession r;
        lock(gate)
        {
            if(recording==null)return null;
            r=recording;recording=null;
            peakQueue=Math.Max(peakQueue,r.Writer.HighWater);
            r.Take.Start=r.Take.Anchor+((r.FirstQpc==0?r.StartQpc:r.FirstQpc)-(r.BeatQpc==0?r.StartQpc:r.BeatQpc))/1e7-r.OffsetMs/1000;
            lastTakeElapsedMs=Math.Round(Math.Max(0,r.EndQpc-r.StartQpc)/10000d,1);
            lastTakeAudioMs=Math.Round(r.Frames*1000d/inputRate,1);
            // Spot a damaged capture independently of the driver's status flags.
            // This is a warning only. Never shorten, stretch or discard a take.
            LastDurationMismatch=Math.Abs(lastTakeElapsedMs-lastTakeAudioMs)>Math.Max(35,lastTakeElapsedMs*.005);
            r.Take.TimingWarning=r.TimingWarning || r.Timeline.Warning || r.BeatQpc==0 || r.FirstQpc==0 ||
                !InputReady || !OutputReady || LastDurationMismatch;
        }
        try { await r.Writer.CompleteAsync(); }
        finally { LastWriteInterrupted=r.Writer.Failed; }
        if(LastWriteInterrupted)r.Take.TimingWarning=true;
        AppLog.Write("capture",$"elapsedMs={lastTakeElapsedMs:F1} audioMs={lastTakeAudioMs:F1} streamHz={inputRate} deliveredHz={deliveredHz} counterHz={deviceCounterHz} leadMs={lastLeadMs} warning={r.Take.TimingWarning}");
        return r.Take;
    }
    public void Refresh(MixSnapshot mix) { lock(gate) { if((playback??pausedPlayback) is { } current)current.Mix=mix; } }
    static MMDevice Device(MMDeviceEnumerator en,string? id,DataFlow flow)=>string.IsNullOrEmpty(id)?en.GetDefaultAudioEndpoint(flow,Role.Multimedia):en.GetDevice(id);
    void Render(string? deviceId)
    {
        try
        {
            using var en=new MMDeviceEnumerator();using var device=Device(en,deviceId,DataFlow.Render);using var client=device.AudioClient;
            var format=client.MixFormat;ValidateFormat(format);outputRate=format.SampleRate;
            using var signal=new AutoResetEvent(false);
            client.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.EventCallback,300000,0,format,Guid.Empty);
            client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            var renderer=client.AudioRenderClient;var clock=client.AudioClockClient;
            long written=0; int size=client.BufferSize;var values=new float[size*format.Channels];var bytes=new byte[size*format.BlockAlign];
            var initial=renderer.GetBuffer(size);Array.Clear(bytes);Marshal.Copy(bytes,0,initial,bytes.Length);renderer.ReleaseBuffer(size,AudioClientBufferFlags.Silent);written+=size;
            client.Start();OutputReady=true;outputReady.Set();
            while(running)
            {
                signal.WaitOne(30);if(!running)break;
                int frames=size-client.CurrentPadding;if(frames<=0)continue;
                clock.GetPosition(out var position,out var qpc);
                long packetQpc=(long)qpc+(long)((written-position*(double)format.SampleRate/clock.Frequency)*1e7/format.SampleRate);
                long now=Now,expected=now+(long)((size-frames)*1e7/format.SampleRate);
                // Some drivers restart or advance the device clock across an underrun.
                // Do not let a stale written-frame counter offset every future punch.
                bool reset=packetQpc<=0||Math.Abs(packetQpc-expected)>1_000_000;
                if(reset)
                {
                    written=(long)Math.Round(position*(double)format.SampleRate/clock.Frequency)+size-frames;
                    packetQpc=expected;clockResets++;
                }
                RenderPacket(values,frames,format.Channels,packetQpc,now,reset);
                Encode(values,bytes,frames*format.Channels,format);
                var ptr=renderer.GetBuffer(frames);Marshal.Copy(bytes,0,ptr,frames*format.BlockAlign);renderer.ReleaseBuffer(frames,AudioClientBufferFlags.None);written+=frames;
            }
            client.Stop();
        }
        catch(Exception e) {outputError=DeviceMessage(e,false);AppLog.Error("audio-output",e);lock(gate)playback=null;}
        finally {OutputReady=false;outputReady.Set();}
    }
    long previousRender;
    internal void RenderPacket(float[] values,int frames,int channels,long packetQpc,long now,bool reset=false)
    {
        lock(gate)
        {
            var p=playback;
            bool interrupted=p is {Qpc:>0} && (reset||previousRender!=0&&now-previousRender>500_000);
            previousRender=now;
            if(p!=null && p.Qpc==0)
            {
                p.StartOutput(packetQpc,outputRate);LastRenderLatencyMs=(packetQpc-now)/10000d;
                if(recording!=null && recording.BeatQpc==0)recording.BeatQpc=packetQpc;
            }
            if(p!=null)
            {
                long shift=p.SyncOutput(packetQpc,frames,outputRate,recording!=null);
                if(shift!=0)
                {
                    lastClockShiftMs=Math.Round(shift/10000d,1);clockCorrections++;
                    if(timingCapture==null)recent.Clear();
                }
                if(interrupted||shift!=0)
                {
                    // The clock may confirm the same underrun several packets later.
                    if(p.LastGapQpc==0||now-p.LastGapQpc>1_000_000)outputGaps++;
                    p.LastGapQpc=now;
                    if(recording!=null)recording.TimingWarning=true;
                    if(timingCapture!=null)timingCapture.Interrupted=true;
                }
            }
            for(int f=0;f<frames;f++)
            {
                double time=p==null?0:p.Start+p.Frames/(double)outputRate;
                if(p!=null && time>=p.End)
                {
                    if(p.Loop && p.End>p.Start) {recent.Clear();p.Frames=0;time=p.Start;}
                    else
                    {
                        if(recording!=null)recording.EndQpc=Math.Min(recording.EndQpc,packetQpc+(long)(f*1e7/outputRate));
                        if(timingCapture==null)recent.Stop(packetQpc+(long)(f*1e7/outputRate));
                        lastPosition=p.End;playback=null;p=null;
                    }
                }
                float live=0;
                if(Monitor)
                {
                    monitorPhase+=inputRate/(double)outputRate;
                    while(monitorPhase>=1) {monitorValue=monitorSamples.Count>0?monitorSamples.Dequeue():0;monitorPhase--;}
                    live=monitorValue;
                }
                float left=0,right=0;
                if(!outputMuted&&p!=null)p.Mix.Stereo(time,out left,out right);
                if(channels==1)left=(left+right)*.5f;
                int index=f*channels;
                values[index]=outputMuted?0:Math.Clamp(left+live,-1,1);
                if(channels>=2)values[index+1]=outputMuted?0:Math.Clamp(right+live,-1,1);
                for(int c=2;c<channels;c++)values[index+c]=0;
                if(p!=null)p.Frames++;
            }
        }
    }
    void Capture(string? deviceId,bool loopback)
    {
        try
        {
            using var en=new MMDeviceEnumerator();using var device=Device(en,deviceId,loopback?DataFlow.Render:DataFlow.Capture);using var client=device.AudioClient;
            var format=client.MixFormat;ValidateFormat(format);inputRate=format.SampleRate;
            using var signal=new AutoResetEvent(false);
            client.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.EventCallback | (loopback?AudioClientStreamFlags.Loopback:0),300000,0,format,Guid.Empty);
            client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());var capture=client.AudioCaptureClient;
            var bytes=new byte[client.BufferSize*format.BlockAlign];
            var mono=new float[client.BufferSize];
            bool floating=Float(format);
            client.Start();InputReady=true;inputReady.Set();
            while(running)
            {
                signal.WaitOne(30);if(!running)break;
                while(capture.GetNextPacketSize()>0)
                {
                    var ptr=capture.GetBuffer(out int frames,out var flags,out long position,out long qpc);
                    try
                    {
                        int length=frames*format.BlockAlign;
                        if(mono.Length<frames){mono=new float[frames];bytes=new byte[length];}
                        if((flags&AudioClientBufferFlags.Silent)==0)Marshal.Copy(ptr,bytes,0,length);
                        else Array.Clear(bytes,0,length);
                        bool badTimestamp=(flags&AudioClientBufferFlags.TimestampError)!=0 || qpc<=0;
                        if(badTimestamp)qpc=Now-(long)(frames*1e7/inputRate);
                        float peak=0;
                        for(int f=0;f<frames;f++)
                        {
                            float v=0;for(int c=0;c<format.Channels;c++)v+=Decode(bytes,(f*format.Channels+c)*format.BitsPerSample/8,format,floating)/format.Channels;
                            if(!float.IsFinite(v)){v=0;badTimestamp=true;}
                            mono[f]=v;peak=Math.Max(peak,Math.Abs(v));
                        }
                        Meter=Math.Max(peak,Meter*.85f);
                        ProcessCapture(mono,frames,qpc,badTimestamp,flags,position);
                    }
                    finally{capture.ReleaseBuffer(frames);}
                }
            }
            client.Stop();
        }
        catch(Exception e){inputError=DeviceMessage(e,true);AppLog.Error("audio-input",e);}
        finally{lock(gate){pendingPunch?.Clear();recent.Arm(false,inputRate);}InputReady=false;inputReady.Set();}
    }
    internal void ProcessCapture(float[] mono,int frames,long qpc,bool badTimestamp,AudioClientBufferFlags flags,long? devicePosition=null)
    {
        lock(gate)
        {
            bool discontinuity=(flags&AudioClientBufferFlags.DataDiscontinuity)!=0;
            ObserveInputClock(qpc,devicePosition,frames,badTimestamp||discontinuity);
            if(recording!=null||playback!=null)
            {
                if(badTimestamp)invalidTimestamps++;
                if(discontinuity)inputGaps++;
            }
            if(Monitor){for(int sample=0;sample<frames;sample++)monitorSamples.Enqueue(mono[sample]);while(monitorSamples.Count>inputRate/5)monitorSamples.Dequeue();}
            else monitorSamples.Clear();
            if(timingCapture!=null)
            {
                timingCapture.Add(mono,frames,qpc,badTimestamp,discontinuity);
                return;
            }
            var r=recording;
            if(pendingPunch is {Token:>0} lead)
            {
                if(playback?.PressToken!=lead.Token||r!=null)lead.Clear();
                else lead.Add(mono,frames,qpc,discontinuity,badTimestamp);
            }
            if(r==null && recent.Armed && playback is {Loop:false,Qpc:>0} rp)
            {
                double song=rp.Start+(qpc-rp.Qpc)/1e7-recentOffset;
                int fromRecent=(int)Math.Clamp(Math.Ceiling(-song*inputRate),0,frames);
                int toRecent=(int)Math.Clamp(Math.Ceiling((rp.End-song)*inputRate),0,frames);
                recent.Add(mono,fromRecent,Math.Max(0,toRecent-fromRecent),song+fromRecent/(double)inputRate,badTimestamp||discontinuity);
            }
            if(r!=null)
            {
                r.LastQpc=Math.Max(r.LastQpc,qpc+(long)(frames*1e7/inputRate));
                var (from,count,gap)=r.Timeline.Slice(inputRate,r.StartQpc,r.EndQpc,qpc,frames,discontinuity,badTimestamp);
                if(count==0)return;
                recoveredFrames+=gap;
                if(r.Writer.Append(mono,from,count,gap))r.Frames+=gap+count;
                else {r.TimingWarning=true;r.EndQpc=Math.Min(r.EndQpc,qpc);playback=null;}
            }
        }
    }
    // Diagnostic only. Never use the driver counter for slicing a mix-format packet.
    long inputClockQpc,inputClockPosition,delivered;
    int deviceCounterHz,deliveredHz;
    void ObserveInputClock(long qpc,long? position,int frames,bool invalid)
    {
        if(invalid||position is not long frame||frame<0){inputClockQpc=0;return;}
        long elapsed=qpc-inputClockQpc;
        if(inputClockQpc!=0&&elapsed>=10_000_000)
        {
            deviceCounterHz=(int)Math.Clamp(Math.Round((frame-inputClockPosition)*1e7/elapsed),0,int.MaxValue);
            deliveredHz=(int)Math.Round(delivered*1e7/elapsed);
        }
        if(inputClockQpc==0||elapsed>=10_000_000||elapsed<0)
        {
            inputClockQpc=qpc;inputClockPosition=frame;delivered=0;
        }
        delivered+=frames;
    }
    static string DeviceMessage(Exception error,bool input)
    {
        string device=input?"Microphone":"Playback device";
        string detail=error.HResult switch
        {
            unchecked((int)0x80070490) or unchecked((int)0x88890004)=>device+" disconnected or missing.",
            unchecked((int)0x80070005)=>"Windows denied access to the "+device.ToLowerInvariant()+". Check privacy settings.",
            _=>device+" unavailable. "+error.Message
        };
        return detail+" Open Audio devices to reconnect.";
    }
    static readonly Guid FloatSubtype=new("00000003-0000-0010-8000-00aa00389b71");
    static bool Float(WaveFormat f)=>f.Encoding==WaveFormatEncoding.IeeeFloat || f is WaveFormatExtensible ex && ex.SubFormat==FloatSubtype;
    static void ValidateFormat(WaveFormat f)
    {
        if(f.BitsPerSample is not (16 or 24 or 32) || Float(f) && f.BitsPerSample!=32)throw new NotSupportedException("Choose a 16, 24 or 32 bit Windows audio format in Sound settings.");
    }
    static float Decode(byte[] b,int i,WaveFormat f,bool floating)=>floating?BitConverter.ToSingle(b,i):f.BitsPerSample switch {16=>BitConverter.ToInt16(b,i)/32768f,24=>(b[i]<<8|b[i+1]<<16|b[i+2]<<24)/2147483648f,_=>BitConverter.ToInt32(b,i)/2147483648f};
    static void Encode(float[] values,byte[] bytes,int count,WaveFormat f)
    {
        if(Float(f)){Buffer.BlockCopy(values,0,bytes,0,count*4);return;}
        int width=f.BitsPerSample/8;
        for(int i=0;i<count;i++)
        {
            int v=(int)(Math.Clamp(values[i],-.999999f,.999999f)*2147483647);
            for(int j=0;j<width;j++)bytes[i*width+j]=(byte)(v>>(8*(j+4-width)));
        }
    }
    public void Dispose()
    {
        running=false;outputThread?.Join(1500);inputThread?.Join(1500);
        TakeWriter? writer;
        lock(gate){pendingPunch?.Clear();writer=recording?.Writer;recording=null;}
        writer?.CompleteAsync().GetAwaiter().GetResult();
        if(outputThread?.IsAlive!=true)outputReady.Dispose();
        if(inputThread?.IsAlive!=true)inputReady.Dispose();
    }
}
