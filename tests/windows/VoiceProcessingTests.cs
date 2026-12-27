namespace MusicLab;

public static class VoiceProcessingTests
{
    public static void Run(Action<bool,string> check)
    {
        const int rate=48000;
        float[] Tone(double frequency)=>Enumerable.Range(0,rate).Select(i=>(float)(.16*Math.Sin(2*Math.PI*frequency*i/rate))).ToArray();
        var raw=Tone(452);var original=raw.ToArray();
        check(Math.Abs(VoiceProcessing.DetectPitch(raw,rate,1,rate/2)-452)<1,"Vocal pitch detector identifies an off-key sustained vocal tone");
        check(VoiceProcessing.DetectPitch(new float[rate],rate,1,rate/2)==0,"Vocal tuning leaves silence unvoiced");
        check(VoiceProcessing.NearestNote(61,0,"major")!=61&&VoiceProcessing.NearestNote(61,0,"chromatic")==61,"Tuning respects the chosen scale instead of always using chromatic notes");
        check(VoiceProcessing.NearestNote(63.1,0,"minor")==63&&VoiceProcessing.NearestNote(63.1,0,"major")==64,"Major and minor produce different valid pitch targets");
        check(!VocalEffects.Valid(new(){Preset="hard_tune",Key=12})&&!VocalEffects.Valid(new(){Preset="hard_tune",Scale="unknown"}),"Invalid Vocal tuning is rejected before processing");
        var take=new Take{File="voice.wav",Start=.25,Duration=1,TrimEnd=1};
        foreach(string preset in new[]{"slap","disco","hard_tune","robot","helium"})
        {
            take.Effects=new(){Preset=preset,Amount=1,Key=0,Scale="major"};
            var rendered=VocalEffects.Render(take,new(raw,rate,1),120);
            check(raw.SequenceEqual(original),preset+" preserves the original samples");
            check(rendered.Start==.25&&rendered.Audio.Duration>=1,preset+" retains song placement and source duration");
            check(rendered.Audio.Samples.All(float.IsFinite)&&rendered.Audio.Samples.Max(Math.Abs)<=.981,preset+" produces finite audio with peak headroom");
            check(!rendered.Audio.Samples.Take(rate).SequenceEqual(raw),preset+" makes an audible change");
            check(rendered.Audio.Samples.SequenceEqual(VocalEffects.Render(take,new(raw,rate,1),120).Audio.Samples),preset+" gives deterministic replay");
            var silent=VocalEffects.Render(take,new(new float[rate],rate,1),120);
            check(silent.Audio.Samples.All(x=>x==0),preset+" cannot create sound from silence");
            if(preset=="hard_tune")check(Math.Abs(VoiceProcessing.DetectPitch(rendered.Audio.Samples,rate,1,rate/2)-440)<2,"Hard Tune corrects 452 Hz to the scale's 440 Hz A");
            if(preset=="helium")check(Math.Abs(VoiceProcessing.DetectPitch(rendered.Audio.Samples,rate,1,rate/2)-452*Math.Pow(2,5d/12))<3,"Helium shifts five semitones without speeding up the take");
        }
        take.Effects=new(){Preset="hard_tune",Amount=0};var audio=new AudioData(raw,rate,1);
        check(ReferenceEquals(VocalEffects.Render(take,audio,120).Audio,audio),"Vocal zero amount is an exact dry bypass");
        take.Effects.Amount=1;take.TrimStart=.2;take.TrimEnd=.8;var changed=raw.ToArray();Array.Fill(changed,.9f,0,(int)(rate*.2));Array.Fill(changed,-.9f,(int)(rate*.8),(int)(rate*.2));
        check(VocalEffects.Render(take,audio,120).Audio.Samples.SequenceEqual(VocalEffects.Render(take,new(changed,rate,1),120).Audio.Samples),"Pitch detection and shifting cannot hear discarded trim audio");
        var stereo=new float[raw.Length*2];for(int i=0;i<raw.Length;i++)stereo[i*2]=raw[i];
        check(VocalEffects.Render(take,new(stereo,rate,2),120).Audio.Samples.Where((_,i)=>i%2==1).All(x=>x==0),"Vocal effects keep a silent stereo channel silent");
        var restored=Json.Decode<VocalSettings>(Json.Encode(new VocalSettings{Preset="hard_tune",Key=9,Scale="minor",Amount=1}));
        check(restored.Key==9&&restored.Scale=="minor"&&VocalEffects.Valid(restored),"Vocal key and scale survive saving and reopening a song");
        var burst=Tone(440);for(int i=0;i<burst.Length;i++)if(i<rate*.35||i>=rate*.5)burst[i]=0;
        var shifted=burst.ToArray();VoiceProcessing.Process(shifted,rate,1,new(){Preset="helium"});
        double Center(float[] values){double moment=0,energy=0;for(int i=0;i<values.Length;i++){double e=values[i]*values[i];moment+=i*e;energy+=e;}return moment/energy/rate;}
        check(Math.Abs(Center(shifted)-Center(burst))<.004,"Pitch shifting compensates its processing delay to within four milliseconds");
    }
}
