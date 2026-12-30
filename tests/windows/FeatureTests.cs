using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using NAudio.Wave;
using QRCoder;

namespace MusicLab;

public static class FeatureTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        RecordFeatureTests.Run(root,check);
        VoiceProcessingTests.Run(check);
        SpeakerCleanup(check);
        ProfileIdentity(check);
        TerritoryTests.Run(root,check);CommunityTests.Run(root,check);
        AuditRegressionTests.Run(root,check);
        const int rate=48000;
        var samples=new float[rate*2];
        for(int i=0;i<samples.Length;i++){double t=i/(double)rate,level=i<rate?.1:.35;samples[i]=(float)(level*(Math.Sin(2*Math.PI*180*t)+.3*Math.Sin(2*Math.PI*3100*t)));}
        var raw=new AudioData(samples,rate,1);var untouched=samples.ToArray();
        var take=new Take{Id="a",Name="Verse",File="a.wav",Start=.2,Duration=2,TrimStart=.1,TrimEnd=1.7,Included=true};
        var p=new Project{BeatFile="beat.wav",Duration=3,Bpm=90,Takes=[take]};
        foreach(var preset in new[]{"clean","punchy","spacey"})
        {
            take.Effects=new(){Preset=preset,Amount=1};var voice=VocalEffects.Render(take,raw,p.Bpm);
            check(samples.SequenceEqual(untouched),preset+" processing leaves every original sample unchanged");
            check(voice.Audio.Samples.All(float.IsFinite)&&voice.Audio.Samples.Max(Math.Abs)<=.981,preset+" produces finite, bounded audio");
            check(!voice.Audio.Samples.Take(1000).SequenceEqual(samples.Skip(4800).Take(1000)),preset+" changes the audible signal");
            check(VocalEffects.Render(take,raw,p.Bpm).Audio.Samples.SequenceEqual(voice.Audio.Samples),preset+" is deterministic across repeated renders and loop restarts");
        }
        take.Effects=new(){Preset="clean",Amount=0};
        check(ReferenceEquals(VocalEffects.Render(take,raw,90).Audio,raw),"Zero Amount is an exact dry bypass");
        take.Effects.Amount=1;take.Effects.Bypassed=true;
        check(ReferenceEquals(VocalEffects.Render(take,raw,90).Audio,raw)&&VocalEffects.Tail(take.Effects,90)==0,"Original bypass retains the raw audio and removes effect tails");
        take.Effects.Bypassed=false;var clean=VocalEffects.Render(take,raw,90);
        double before=VocalEffects.Level(VocalEffects.Dry(take,raw),.3,1.9),after=VocalEffects.Level(clean,.3,1.9);
        check(Math.Abs(20*Math.Log10(after/before))<.2,"Clean Rap preview is level matched to the original within 0.2 dB");
        var silence=new AudioData(new float[rate*2],rate,1);take.Effects.Preset="spacey";
        check(VocalEffects.Render(take,silence,90).Audio.Samples.All(x=>x==0),"Presets cannot turn silence into noise or invalid samples");
        var spaced=VocalEffects.Render(take,raw,90);
        check(spaced.TrimEnd>take.TrimEnd-take.TrimStart&&spaced.Audio.At(1.62,0)!=0,"Spacey Adlib retains echo after the trimmed vocal ends");
        var outsideTrim=samples.ToArray();
        for(int i=0;i<outsideTrim.Length;i++)if(i<4800||i>=81600)outsideTrim[i]=.9f;
        check(VocalEffects.Render(take,new AudioData(outsideTrim,rate,1),90).Audio.Samples.SequenceEqual(spaced.Audio.Samples),"Discarded trim audio cannot feed the preset or its echo tail");
        var stereoSamples=new float[samples.Length*2];for(int i=0;i<samples.Length;i++)stereoSamples[i*2]=samples[i];
        var stereo=VocalEffects.Render(take,new AudioData(stereoSamples,rate,2),90);
        check(stereo.Audio.Channels==2&&stereo.Audio.Samples.Where((_,i)=>i%2==1).All(x=>x==0),"Stereo presets preserve channels without bleeding voice into a silent channel");
        var mixBeat=new AudioData(new float[rate*3],rate,1);
        var mixed=PlaybackMix.Build(p,path=>path==p.BeatFile?mixBeat:raw);
        var seekOrder=new[]{2.1,.8,.31,2.1,.8};
        check(seekOrder.All(time=>mixed.Sample(time,0)==spaced.Audio.At(time-spaced.Start,0)),"Song mixing and out-of-order seeks read the same aligned processed samples and tail");
        check(PlaybackMix.Range(p,take).End>take.Start+take.TrimEnd,"Take and writing replay include the audible effect tail");
        var atEnd=Json.Clone(take);atEnd.Start=2;
        check(PlaybackMix.Range(p,atEnd).End==p.Duration,"Effect tails stop at the instrumental boundary");
        check(VocalEffects.Delay(90)!=VocalEffects.Delay(120)&&VocalEffects.Delay(0)==VocalEffects.Delay(90),"Echo follows BPM, with a stable fallback for unknown tempo");
        var cache=new VocalRenderCache();var first=cache.Get(p,take,raw);take.Effects.Amount=.25;var next=cache.Get(p,take,raw);
        check(!ReferenceEquals(first.Audio,next.Audio),"Changing Amount invalidates the processed cache");
        var amount=next;take.TrimStart=.2;next=cache.Get(p,take,raw);
        check(!ReferenceEquals(amount.Audio,next.Audio)&&next.Start==.4,"Changing trim rerenders the voice at its original song position");
        var trimmed=next;p.Bpm=120;next=cache.Get(p,take,raw);
        check(!ReferenceEquals(trimmed.Audio,next.Audio),"Changing BPM invalidates tempo-synced vocal processing");
        take.Gain=2;check(cache.Get(p,take,raw).Gain==2,"Cached processing respects later take-volume changes");take.Gain=1;
        p.NewTakeEffects=new(){Preset="punchy",Amount=.4};var created=RecordingTake.Create(p,null);created.Effects.Amount=.9;
        check(created.Effects.Preset=="punchy"&&p.NewTakeEffects.Amount==.4,"New takes inherit an independent copy of the beat's chosen preset");
        check(Json.Decode<Take>("{\"id\":\"legacy\"}").Effects.Preset=="dry","Older recordings load without effects being silently applied");

        var beat=new AudioData(new float[rate*3],rate,1);take.Effects=new();take.TrimStart=0;take.TrimEnd=2;
        var b=Json.Clone(take);b.Id="b";b.File="b.wav";b.Gain=2;b.Start=.4;b.Included=false;p.Takes.Add(b);
        AudioData Load(string path)=>path=="beat.wav"?beat:raw;
        var plan=TakeComparison.Build(p,take,b,Load);
        check(plan.Start==.2&&plan.End==2.4,"A/B comparison uses a shared range without moving either take");
        check(Math.Abs(plan.GainB-.5)<1e-6&&plan.GainA==1,"A/B reduces the louder take to match; saved gains stay unchanged");
        check(take.Gain==1&&b.Gain==2&&take.Included&&!b.Included,"Comparison never changes gains or song inclusion");
        var unMatched=TakeComparison.Build(p,take,b,Load,false,false);
        check(unMatched.GainA==1&&unMatched.GainB==1,"Turning comparison volume matching off restores the saved mix levels");
        bool rejected=false;try{TakeComparison.Build(p,take,take,Load);}catch(InvalidOperationException){rejected=true;}
        check(rejected,"Comparing the same take to itself is rejected");
        var cursor=new AudioEngine.Playback(plan.A,plan.Start,plan.End,true){Qpc=10000000,Frames=30000};
        double position=cursor.PositionAt(11000000);cursor.Mix=plan.B;
        check(cursor.PositionAt(11000000)==position&&cursor.Frames==30000,"Switching A/B mix preserves the playback clock and queued frame position");

        var hook=SectionMarkers.Save(p,null,"Hook",1.5);SectionMarkers.Save(p,null,"Marker A",.2);
        check(p.Markers[0].Name=="Marker A"&&p.Markers[1].Id==hook.Id,"Markers sort chronologically, independent of creation order");
        SectionMarkers.Save(p,hook.Id,"Hook 2",1.7);
        check(p.Markers.Count==2&&hook.Name=="Hook 2"&&hook.Position==1.7,"Renaming and moving a section preserves its identity");
        rejected=false;try{SectionMarkers.Save(p,null," ",1);}catch(InvalidOperationException){rejected=true;}
        check(rejected&&p.Markers.Count==2,"Blank markers are rejected without changing existing sections");
        rejected=false;try{SectionMarkers.Save(p,null,"Outside",3);}catch(InvalidOperationException){rejected=true;}
        check(rejected,"Markers cannot be placed past the playable song boundary");
        var reopened=Json.Clone(p);
        check(reopened.Markers[1].Name=="Hook 2"&&reopened.NewTakeEffects.Preset=="punchy","Markers and future-take defaults survive serialization");
        RemoteStudio(check);
        PhoneShare(root,check);
        Storage(root,check);
        Producer(root,check);
    }

    static void ProfileIdentity(Action<bool,string> check)
    {
        var library=new LibraryData();var writing=new Writing{Title="Test writing",Text="Sample text for ownership test"};LyricWriting.Normalize(writing);library.Writings.Add(writing);
        string password=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var profile=ProfileAccounts.Create(library,"Jamie.Beats","Jamie",password);
        check(library.ActiveProfileId==profile.Id&&writing.OwnerProfileId==profile.Id&&profile.PasswordHash!=password,"Profiles hash passwords and claim existing unassigned lyrics without storing plaintext");
        bool rejected=false;try{ProfileAccounts.Login(library,"jamie.beats",password+"x");}catch(InvalidOperationException){rejected=true;}
        check(rejected&&ProfileAccounts.Login(library,"JAMIE.BEATS",password).Id==profile.Id,"Profile login is case-insensitive for usernames and rejects a wrong password");
        string challenge=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();byte[] proof=HMACSHA256.HashData(Convert.FromBase64String(profile.PasswordHash),System.Text.Encoding.UTF8.GetBytes(challenge));
        check(ProfileAccounts.VerifyProof(profile,challenge,Convert.ToBase64String(proof))&&!ProfileAccounts.VerifyProof(profile,challenge,Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),"Pocket login validates a one-time password proof without transmitting the password");
        LibraryValidation.Check(library);var reopened=Json.Clone(library);
        check(reopened.Profiles.Single().DisplayName=="Jamie"&&reopened.Writings.Single().OwnerProfileId==profile.Id,"Profile identity and lyric ownership survive library serialization");
    }

    static void SpeakerCleanup(Action<bool,string> check)
    {
        const int rate=16000;var reference=new float[rate*6];var random=new Random(7341);
        double low=0;for(int i=0;i<reference.Length;i++){double noise=random.NextDouble()*2-1;low=.82*low+.18*noise;reference[i]=(float)(.16*noise+.12*low+.05*Math.Sin(2*Math.PI*193*i/rate)+.03*Math.Sin(2*Math.PI*977*i/rate));}
        int frames=rate*3,delay=(int)(.136*rate);var voice=new float[frames];var captured=new float[frames];
        for(int i=0;i<frames;i++){voice[i]=(float)(.09*Math.Sin(2*Math.PI*(350+80*Math.Sin(i/(double)rate))*i/rate));int source=rate+i-delay;double echo=source>=0&&source<reference.Length?.72*reference[source]:0;captured[i]=(float)(voice[i]+echo);}
        var original=captured.ToArray();var beatData=new AudioData(reference,rate,1);double xy=0,xx=0,yy=0;for(int i=0;i<frames;i+=4){double x=beatData.At(1+(i-delay)/(double)rate,0),y=captured[i];xy+=x*y;xx+=x*x;yy+=y*y;}double expectedCorrelation=xy/Math.Sqrt(xx*yy);
        var result=SpeakerCleaner.Process(new AudioData(captured,rate,1),beatData,1);
        double before=0,after=0;for(int i=0;i<frames;i++){before+=Math.Pow(captured[i]-voice[i],2);after+=Math.Pow(result.Audio.Samples[i]-voice[i],2);}
        check(captured.SequenceEqual(original),"Speaker Clean never changes the original phone capture");
        check(Math.Abs(result.DelayMs-136)<8,$"Speaker Clean measures the known loudspeaker delay ({result.DelayMs:F1} ms, correlation {result.Correlation:F3}, expected {expectedCorrelation:F3})");
        check(after<before*.65&&result.Quality>20,"Reference cancellation substantially reduces a synthetic leaked instrumental");
    }
    static void RemoteStudio(Action<bool,string> check)
    {
        string assets=Path.Combine(AppContext.BaseDirectory,"remote");string received="";
        using var server=new RemoteStudioServer(assets,value=>received=value,TimeSpan.FromMinutes(1));
        using var client=new HttpClient();
        var page=client.GetAsync(server.LocalUrl).GetAwaiter().GetResult();string html=page.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        check(page.StatusCode==HttpStatusCode.OK&&html.Contains("Vocals",StringComparison.OrdinalIgnoreCase)&&html.Contains("Drums",StringComparison.OrdinalIgnoreCase)&&html.Contains("Bass",StringComparison.OrdinalIgnoreCase)&&html.Contains("Melody",StringComparison.OrdinalIgnoreCase)&&html.Contains("Tap to record",StringComparison.OrdinalIgnoreCase),"Phone remote serves the four-stem lyric, transport and tap-recording surface from its private link");
        check(page.Headers.CacheControl?.NoStore==true&&page.Headers.TryGetValues("Content-Security-Policy",out var policies)&&policies.Single().Contains("default-src 'self'")&&page.Headers.TryGetValues("Permissions-Policy",out var permissions)&&permissions.Single().Contains("microphone=(self)"),"Phone remote disables caching and restricts microphone access to its own secure page");
        var waiting=client.GetAsync(new Uri(new Uri(server.LocalUrl),"signal/offer")).GetAwaiter().GetResult();check(waiting.StatusCode==HttpStatusCode.NoContent,"Phone pairing can poll safely while the desktop is still creating its offer");
        server.SetOffer("{\"type\":\"offer\",\"sdp\":\"demo\"}");
        string offer=client.GetStringAsync(new Uri(new Uri(server.LocalUrl),"signal/offer")).GetAwaiter().GetResult();using var offerJson=System.Text.Json.JsonDocument.Parse(offer);
        check(offerJson.RootElement.GetProperty("offer").GetString()=="{\"type\":\"offer\",\"sdp\":\"demo\"}","Phone pairing returns the current WebRTC offer without exposing a media file URL");
        var answerBody=new StringContent("{\"answer\":\"{\\\"type\\\":\\\"answer\\\",\\\"sdp\\\":\\\"phone\\\"}\"}",System.Text.Encoding.UTF8,"application/json");
        var accepted=client.PostAsync(new Uri(new Uri(server.LocalUrl),"signal/answer"),answerBody).GetAwaiter().GetResult();
        check(accepted.StatusCode==HttpStatusCode.OK&&received.Contains("phone"),"Phone pairing accepts an answer and returns it directly to the desktop session");
        var missing=client.GetAsync(server.LocalOrigin+"/wrong-session/").GetAwaiter().GetResult();
        check(missing.StatusCode==HttpStatusCode.NotFound,"Phone remote rejects links without the session's unguessable token");
        string pairingFile=Path.Combine(Path.GetTempPath(),"pocket-pairing-"+Guid.NewGuid().ToString("N"),"pairing.json");
        try
        {
            string followPath=RemoteStudioPairing.SessionPath(assets,"record","song-a");
            check(followPath==RemoteStudioPairing.SessionPath(assets,"record","song-b")
                &&followPath!=RemoteStudioPairing.PathForLibrary(assets,"record","song-a")
                &&followPath!=RemoteStudioPairing.SessionPath(assets,"inspo","song-a")
                &&followPath!=RemoteStudioPairing.SessionPath(assets+"-other","record","song-a"),
                "Studio follows songs within one library without upgrading legacy or practice links");
            var pairing=new RemoteStudioPairing{Kind="record",TargetId="remembered-project"};string rememberedUrl;
            using(var first=new RemoteStudioServer(assets,_=>{},pairing:pairing)){rememberedUrl=first.LocalUrl;pairing.Save(pairingFile);}
            var restored=RemoteStudioPairing.Load(pairingFile);
            using(var reopened=new RemoteStudioServer(assets,_=>{},pairing:restored))
            {
                check(reopened.LocalUrl==rememberedUrl,"Reopening the desktop preserves the saved phone address and private pairing key");
                check(client.GetAsync(rememberedUrl+"api/ping").GetAwaiter().GetResult().StatusCode==HttpStatusCode.OK,"A previously paired phone can reach the reopened desktop without scanning again");
                check(client.GetAsync(reopened.LocalOrigin+"/incorrect-key/api/ping").GetAwaiter().GetResult().StatusCode==HttpStatusCode.NotFound,"Remembered pairing still rejects an incorrect private key");
            }
            using var reset=new RemoteStudioServer(assets,_=>{},pairing:new RemoteStudioPairing());
            string oldPath=new Uri(rememberedUrl).AbsolutePath;
            check(client.GetAsync(reset.LocalOrigin+oldPath+"api/ping").GetAwaiter().GetResult().StatusCode==HttpStatusCode.NotFound,"Resetting pairing invalidates the previous phone key");
        }
        finally{if(File.Exists(pairingFile))File.Delete(pairingFile);Directory.Delete(Path.GetDirectoryName(pairingFile)!);}
        int probes=0;bool reachable=RemoteStudioServer.WaitUntilReachable("https://phone.invalid/",_=>Task.FromResult(++probes>=3),TimeSpan.FromSeconds(1),TimeSpan.Zero).GetAwaiter().GetResult();
        check(reachable&&probes==3,"Phone pairing retries public DNS for a newly-created link before showing its QR code");
        bool slow=RemoteStudioServer.WaitUntilReachable("https://phone.invalid/",_=>Task.FromResult(false),TimeSpan.FromMilliseconds(5),TimeSpan.FromMilliseconds(1)).GetAwaiter().GetResult();
        check(!slow,"A slow DNS or HTTPS readiness check no longer rejects a registered phone tunnel");
        string audio=Path.GetTempFileName(),app=Path.GetTempFileName();try
        {
            byte[] source=Enumerable.Range(0,4096).Select(x=>(byte)(x%251)).ToArray(),appBytes=Enumerable.Range(0,512).Select(x=>(byte)(255-x%251)).ToArray();File.WriteAllBytes(audio,source);File.WriteAllBytes(app,appBytes);string nativeCommand="";
            using var nativeServer=new RemoteStudioServer(assets,_=>{},TimeSpan.FromMinutes(1),new("record","project-1","Pocket beat",audio,8,120,"Verse",audio,[new("pad-0","pad","Kick",app,Group:"pads")]),(command,args)=>{nativeCommand=command;if(command=="remoteRecordControl"&&args.TryGetProperty("action",out var action)&&action.GetString()=="reject")throw new InvalidOperationException("Rejected test command");object value=command switch{"remoteRecordTransport"=>new{revision=7,position=2.5,playing=true},"remoteProfileChallenge"=>new{challenge="one-time",salt="c2FsdA==",iterations=210000},"remoteProfileLogin"=>new{profile=new{id="profile",username="jamie",displayName="Jamie"},writings=new[]{new{id="writing",title="Verse",text="Words"}}},_=>new{offset=args.TryGetProperty("data",out var data)?Convert.FromBase64String(data.GetString()??"").Length:0,chunkLimit=512*1024}};return Task.FromResult<object?>(value);},new(app,2,"0.2.0"));
            var beginUrl=new Uri(new Uri(nativeServer.LocalUrl),"api/takes/begin");
            using var stale=client.PostAsync(beginUrl,new StringContent("""{"targetId":"previous"}""",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();
            check(stale.StatusCode==HttpStatusCode.Conflict&&nativeCommand=="","A pending phone take cannot land on the next song");
            using var matching=client.PostAsync(beginUrl,new StringContent("""{"targetId":"project-1"}""",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();
            check(matching.IsSuccessStatusCode&&nativeCommand=="remoteTakeBegin","Reopening the original song accepts the queued take");
            using var stash=client.PostAsync(nativeServer.LocalUrl+"api/stash",new StringContent(
                Json.Encode(new{action="save",text=new string('a',6000)}),System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();
            check(stash.IsSuccessStatusCode&&nativeCommand=="remoteStash","Paired Studio accepts passages larger than a transport command");
            using var unpaired=client.PostAsync(nativeServer.LocalOrigin+"/api/stash",new StringContent("""{"action":"list"}""")).GetAwaiter().GetResult();
            check(!unpaired.IsSuccessStatusCode,"A Stash request requires the paired session path");
            using var routes=System.Text.Json.JsonDocument.Parse(client.GetStringAsync(nativeServer.LocalUrl+"api/ping").GetAwaiter().GetResult());
            check(routes.RootElement.GetProperty("ok").GetBoolean()&&routes.RootElement.GetProperty("localUrls").EnumerateArray()
                .All(url=>new Uri(url.GetString()!).AbsolutePath==new Uri(nativeServer.LocalUrl).AbsolutePath),
                "Studio advertises live network addresses under the same pairing");
            string quickJson=client.GetStringAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/manifest?quick=1")).GetAwaiter().GetResult();
            using var quick=System.Text.Json.JsonDocument.Parse(quickJson);
            check(quick.RootElement.GetProperty("deferredMix").GetBoolean()&&quick.RootElement.GetProperty("assets").GetArrayLength()==0&&
                quick.RootElement.GetProperty("pocketAppBytes").GetInt64()==0,"Fast Studio boot defers take downloads and APK hashing");
            string nativeManifest=client.GetStringAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/manifest")).GetAwaiter().GetResult();using var nativeJson=System.Text.Json.JsonDocument.Parse(nativeManifest);
            check(nativeJson.RootElement.GetProperty("protocol").GetInt32()==2&&nativeJson.RootElement.GetProperty("title").GetString()=="Pocket beat"&&nativeJson.RootElement.GetProperty("instrumentalBytes").GetInt64()==source.Length&&nativeJson.RootElement.GetProperty("coverBytes").GetInt64()==source.Length&&nativeJson.RootElement.GetProperty("assets").GetArrayLength()==1,"First Draft Pocket receives a versioned, hashed instrumental, cover and session-asset manifest");
            byte[] downloadedAsset=client.GetByteArrayAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/assets/pad-0")).GetAwaiter().GetResult();check(downloadedAsset.SequenceEqual(appBytes),"First Draft Pocket downloads verified pad, take and stem assets through the private session");
            using var exploreUpdates=new RemoteStudioServer(assets,_=>{},nativeApp:new(app,2,"0.2.0"));
            using var updateOnly=System.Text.Json.JsonDocument.Parse(client.GetStringAsync(new Uri(new Uri(exploreUpdates.LocalUrl),"api/app-update")).GetAwaiter().GetResult());
            check(updateOnly.RootElement.GetProperty("pocketAppVersionCode").GetInt32()==2&&updateOnly.RootElement.GetProperty("pocketAppSha256").GetString()==Convert.ToHexString(SHA256.HashData(appBytes)).ToLowerInvariant(),"Explore's independent update manifest advertises the exact private APK without starting a microphone session");
            check(nativeJson.RootElement.GetProperty("pocketAppVersionCode").GetInt32()==2&&nativeJson.RootElement.GetProperty("pocketAppBytes").GetInt64()==appBytes.Length,"Phone sessions advertise a private verified First Draft Pocket update");
            byte[] downloadedApp=client.GetByteArrayAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/pocket-app")).GetAwaiter().GetResult();check(downloadedApp.SequenceEqual(appBytes),"First Draft Pocket updates download through the current private phone session");
            string transport=client.GetStringAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/transport")).GetAwaiter().GetResult();using var transportJson=System.Text.Json.JsonDocument.Parse(transport);check(nativeCommand=="remoteRecordTransport"&&transportJson.RootElement.GetProperty("revision").GetInt64()==7&&transportJson.RootElement.GetProperty("playing").GetBoolean(),"First Draft Pocket polls revisioned desktop transport commands");
            var control=client.PostAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/control"),new StringContent("{\"action\":\"seek\",\"position\":1.25,\"play\":true}",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();check(control.StatusCode==HttpStatusCode.OK&&nativeCommand=="remoteRecordControl","Phone playback state reaches the desktop through the native control endpoint");
            var profileChallenge=client.PostAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/profile/challenge"),new StringContent("{\"username\":\"jamie\"}",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();var profileLogin=client.PostAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/profile/login"),new StringContent("{\"challenge\":\"one-time\",\"proof\":\"proof\"}",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();check(profileChallenge.StatusCode==HttpStatusCode.OK&&profileLogin.StatusCode==HttpStatusCode.OK&&nativeCommand=="remoteProfileLogin","First Draft Pocket profile challenge and lyric sync stay inside the private session API");
            var rejected=client.PostAsync(new Uri(new Uri(nativeServer.LocalUrl),"api/control"),new StringContent("{\"action\":\"reject\"}",System.Text.Encoding.UTF8,"application/json")).GetAwaiter().GetResult();string rejectedText=rejected.Content.ReadAsStringAsync().GetAwaiter().GetResult();check(rejected.StatusCode==HttpStatusCode.Conflict&&rejectedText.Contains("Rejected test command"),"Native control errors return a readable HTTP response instead of closing the phone connection");
            using var rangeRequest=new HttpRequestMessage(HttpMethod.Get,new Uri(new Uri(nativeServer.LocalUrl),"api/instrumental"));rangeRequest.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(10,29);var rangeResponse=client.Send(rangeRequest);byte[] range=rangeResponse.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            check(rangeResponse.StatusCode==HttpStatusCode.PartialContent&&range.SequenceEqual(source[10..30]),"First Draft Pocket can resume its instrumental download by byte range");
            using var chunkRequest=new HttpRequestMessage(HttpMethod.Put,new Uri(new Uri(nativeServer.LocalUrl),"api/takes/take-1234/chunk?offset=0")){Content=new ByteArrayContent([1,2,3,4])};var chunkResponse=client.Send(chunkRequest);
            check(chunkResponse.StatusCode==HttpStatusCode.OK&&nativeCommand=="remoteTakeChunk","First Draft Pocket forwards acknowledged take chunks to the desktop project");
        }
        finally{File.Delete(audio);File.Delete(app);}
    }
    static void PhoneShare(string root,Action<bool,string> check)
    {
        var folder=Path.Combine(root,"phone-share");Directory.CreateDirectory(folder);
        string source=Path.Combine(folder,"temporary-share.mp3");
        byte[] original=Enumerable.Range(0,4096).Select(i=>(byte)(i%251)).ToArray();File.WriteAllBytes(source,original);
        var signals=new ConcurrentQueue<string>();
        using(var server=new PhoneShareServer(source,"Demo & take.mp3",signals.Enqueue,TimeSpan.FromMinutes(1),[IPAddress.Loopback]))
        using(var client=new HttpClient())
        {
            var page=client.GetAsync(server.LoopbackUrl).GetAwaiter().GetResult();
            string html=page.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            check(page.StatusCode==HttpStatusCode.OK&&html.Contains("Download MP3")&&html.Contains("Demo &amp; take.mp3")&&page.Headers.CacheControl?.NoStore==true,"Phone share serves a private, no-cache download page from its random link");
            check(page.Headers.TryGetValues("Content-Security-Policy",out var policies)&&policies.Single().Contains("default-src 'none'"),"Phone download page blocks outside scripts and resources");
            using var listenRequest=new HttpRequestMessage(HttpMethod.Head,server.LoopbackDownloadUrl+"?listen=1");var listen=client.Send(listenRequest);
            check(listen.StatusCode==HttpStatusCode.OK&&listen.Content.Headers.ContentDisposition?.DispositionType=="inline","Listen first opens the MP3 in the phone browser instead of forcing another download");
            var missing=client.GetAsync(new Uri(new Uri(server.LoopbackUrl),"/not-the-share-token")).GetAwaiter().GetResult();
            check(missing.StatusCode==HttpStatusCode.NotFound,"Phone share rejects requests without its unguessable token");
            using var request=new HttpRequestMessage(HttpMethod.Get,server.LoopbackDownloadUrl);request.Headers.Range=new RangeHeaderValue(10,29);
            var partial=client.Send(request);byte[] range=partial.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            check(partial.StatusCode==HttpStatusCode.PartialContent&&range.SequenceEqual(original[10..30])&&partial.Content.Headers.ContentRange?.From==10&&partial.Content.Headers.ContentRange?.To==29,"Phone share supports bounded MP3 range requests for mobile playback");
            using var invalidRequest=new HttpRequestMessage(HttpMethod.Get,server.LoopbackDownloadUrl);invalidRequest.Headers.TryAddWithoutValidation("Range","bytes=30-10");
            var invalidRange=client.Send(invalidRequest);
            check(invalidRange.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable&&invalidRange.Content.Headers.ContentRange?.Length==original.Length,"Phone share safely rejects malformed mobile range requests");
            byte[] downloaded=client.GetByteArrayAsync(server.LoopbackDownloadUrl).GetAwaiter().GetResult();
            SpinWait.SpinUntil(()=>signals.Contains("downloaded"),1000);
            check(downloaded.SequenceEqual(original)&&signals.Count(x=>x=="connected")==1&&signals.Count(x=>x=="downloaded")==1,"Phone share transfers the exact MP3 and reports preview and completed download separately");
            byte[] qr=PngByteQRCodeHelper.GetQRCode(server.Url,QRCodeGenerator.ECCLevel.Q,12);
            check(qr.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),"Phone share creates a scannable PNG QR code for the local link");
        }
        check(!File.Exists(source),"Stopping phone share removes its temporary MP3");
        var readers=new ConcurrentQueue<string>();
        using(var server=new PhoneShareServer(new PhoneShareDocument("Take 64 — lyrics","# Verse 1 [16 bars]\nTest bar one\n<script>bad()</script>"),readers.Enqueue,TimeSpan.FromMinutes(1),[IPAddress.Loopback]))
        using(var first=new HttpClient())using(var second=new HttpClient())
        {
            var response=first.GetAsync(server.LoopbackUrl).GetAwaiter().GetResult();string page=response.Content.ReadAsStringAsync().GetAwaiter().GetResult();string another=second.GetStringAsync(server.LoopbackUrl).GetAwaiter().GetResult();
            SpinWait.SpinUntil(()=>readers.Contains("connected"),1000);
            check(response.StatusCode==HttpStatusCode.OK&&page.Contains("Take 64 — lyrics")&&page.Contains("<h2>Verse 1 [16 bars]</h2>")&&page.Contains("&lt;script&gt;bad()&lt;/script&gt;")&&!page.Contains("Download")&&another==page,"Lyric QR sharing opens the complete escaped writing directly for multiple readers");
            check(response.Headers.CacheControl?.NoStore==true&&response.Headers.TryGetValues("Content-Security-Policy",out var documentPolicies)&&documentPolicies.Single().Contains("default-src 'none'")&&readers.Count(x=>x=="connected")==1,"Shared lyric pages are private-token, no-cache documents with one connection signal");
            check(server.Url.Contains("/",StringComparison.Ordinal)&&PngByteQRCodeHelper.GetQRCode(server.Url,QRCodeGenerator.ECCLevel.Q,12).Length>100,"Shared lyrics use the same scannable local-network QR foundation");
        }
    }
    static void Storage(string root,Action<bool,string> check)
    {
        var folder=Path.Combine(root,"features-library");var store=new LibraryStore(folder);
        check(store.Data.Version==13&&store.Data.Inspirations.Count==0&&store.Data.VideoPlans.Count==0&&store.Data.Profiles.Count==0,"A fresh install starts with empty private Inspo, Videos and profile libraries");
        var practiceSource=Path.Combine(root,"Practice Artist - Practice Song.wav");
        using(var practiceWav=new WaveFileWriter(practiceSource,WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))practiceWav.WriteSamples(Enumerable.Repeat(.12f,48000).ToArray(),0,48000);
        var practice=store.ImportInspirationAudio(practiceSource);
        practice.Lyrics="[Verse]\nFirst practice line";practice.Notes="Watch the pocket";
        practice.Loops.Add(new(){Name="First bar",Start=.1,End=.8});practice.LineNotes.Add(new(){Line=1,Syllables=5,Note="Stress practice"});store.Save();
        check(practice.Artist=="Practice Artist"&&practice.Title=="Practice Song"&&practice.AudioMime=="audio/wav"&&practice.AudioUpdated>DateTime.UtcNow.AddMinutes(-1)&&Math.Abs(practice.AudioDuration-1)<.01&&practice.AudioPeaks.Count>100&&WaveformSpectrum.Valid(practice.AudioSpectrum)&&practice.AudioSpectrum.Length>100&&File.Exists(store.PathFor(practice.AudioFile)),"Dropping audio creates a private reference from its filename with a reloadable frequency-coloured waveform");
        var bundledInspo=Path.Combine(AppContext.BaseDirectory,"assets","inspo");check(!Directory.Exists(bundledInspo)||!Directory.EnumerateFiles(bundledInspo).Any(),"The application package contains no bundled personal inspiration catalog, lyrics or covers");
        string stemFolder=store.PathFor($"inspo/{practice.Id}/stems/clean");Directory.CreateDirectory(stemFolder);var stemSet=new InspirationStemSet{Mode="clean",Model="htdemucs",MasterGain=.5};
        foreach(var (name,level) in new[]{("vocals",.02f),("drums",.03f),("bass",.04f),("other",.05f)}){string relative=$"inspo/{practice.Id}/stems/clean/{name}.wav",file=store.PathFor(relative);using(var writer=new WaveFileWriter(file,WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))writer.WriteSamples(Enumerable.Repeat(level,48000).ToArray(),0,48000);stemSet.Stems.Add(new(){Name=name,File=relative,Size=new FileInfo(file).Length,Duration=1,Peaks=[level],Muted=name=="vocals"});}practice.StemSets.Add(stemSet);store.Save();var rendered=StemMixing.Render(store,practice,stemSet,0,1);
        check(rendered.Duration==1&&Math.Abs(rendered.Samples[0]-.06f)<.002&&practice.StemSets.Single().Stems.Count==4,"A cached Clean stem mix stays aligned and respects mute, gains and master level");
        string practicePath=store.PathFor(practice.AudioFile),practiceHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(practicePath))),stemHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(store.PathFor(stemSet.Stems[0].File)))),replacementSource=Path.Combine(root,"replacement.wav");
        using(var replacementWav=new WaveFileWriter(replacementSource,WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))replacementWav.WriteSamples(Enumerable.Repeat(.42f,24000).ToArray(),0,24000);
        bool replacementRejected=false;using(var lockedLibrary=new FileStream(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))try{store.ImportInspirationAudio(replacementSource,practice);}catch(IOException){replacementRejected=true;}
        var retainedPractice=store.Data.Inspirations.Single();
        check(replacementRejected&&retainedPractice.AudioDuration==1&&retainedPractice.Loops.Single().Name=="First bar"&&retainedPractice.StemSets.Count==1&&Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(practicePath)))==practiceHash&&Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(store.PathFor(retainedPractice.StemSets[0].Stems[0].File))))==stemHash,"A failed practice-audio replacement restores the previous file, waveform, loops and stem cache");
        var replacementStore=new LibraryStore(Path.Combine(root,"successful-inspo-replacement"));
        var replacementTarget=replacementStore.ImportInspirationAudio(practiceSource);string replacementId=replacementTarget.Id,firstReplacementHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(replacementStore.PathFor(replacementTarget.AudioFile)))),firstReplacementUrlVersion=replacementTarget.AudioUpdated.Ticks.ToString();
        Thread.Sleep(2);replacementStore.ImportInspirationAudio(replacementSource,replacementTarget);var reopenedReplacement=new LibraryStore(replacementStore.Root).Data.Inspirations.Single();string secondReplacementHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(replacementStore.PathFor(reopenedReplacement.AudioFile))));
        check(reopenedReplacement.Id==replacementId&&Math.Abs(reopenedReplacement.AudioDuration-.5)<.01&&firstReplacementHash!=secondReplacementHash&&reopenedReplacement.AudioUpdated.Ticks.ToString()!=firstReplacementUrlVersion,"Replacing Inspo audio keeps the selected song, commits the new file and changes its media version");
        var source=Path.Combine(root,"preset-original.wav");
        using(var wav=new WaveFileWriter(source,WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))wav.WriteSamples(Enumerable.Repeat(.1f,48000).ToArray(),0,48000);
        var p=store.Import(source);p.NewTakeEffects=new(){Preset="clean",Amount=.7};SectionMarkers.Save(p,null,"Verse",.1);
        var t=RecordingTake.Create(p,null);Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(t.File))!);File.Copy(source,store.PathFor(t.File));store.Finish(p,t);
        var original=SHA256.HashData(File.ReadAllBytes(store.PathFor(t.File)));var copy=store.Duplicate(p,t);copy.Effects.Amount=.2;store.Save();
        check(t.Effects.Amount==.7&&copy.Effects.Preset=="clean","Duplicated presets are independently editable");
        check(!Directory.Exists(store.PathFor("socials"))&&!Directory.Exists(store.PathFor("videos")),"New libraries skip retired media folders");
        // Simulate a project saved by an earlier release, including the original media files.
        var artwork=new SocialAsset{File="socials/old/original.png",Size=4,Caption="Friday release",Tags=["release","hook"]};
        var frame=new VideoAsset{File="videos/old/frame.png",Size=4};
        foreach(var relative in new[]{artwork.File,frame.File})
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(relative))!);
            File.WriteAllBytes(store.PathFor(relative),[1,2,3,4]);
        }
        store.Data.SocialAssets.Add(artwork);store.Data.SocialCampaigns.Add(new(){Name="First single"});
        store.Data.VideoPlans.Add(new(){LinkedProjectId=p.Id,Assets=[frame],Scenes=[new(){Title="Opening",Start=.35,Duration=2.5,AssetId=frame.Id,DrawingJson="[{\"type\":\"stroke\"}]" }]});
        store.Save();
        var backup=Path.Combine(root,"features-backup.musiclab");store.Backup(backup);store.Restore(backup);
        check(store.Current!.Markers.Single().Name=="Verse"&&store.Current.Takes.Single(x=>x.Id==copy.Id).Effects.Amount==.2,"Backup restores vocal presets, default presets and section markers");
        check(store.Data.Inspirations.Count==1&&store.Data.Inspirations[0].Loops.Single().Name=="First bar"&&store.Data.Inspirations[0].LineNotes.Single().Syllables==5,"Portable backup retains private Inspo audio practice data");
        check(store.Data.SocialAssets.Single().Caption=="Friday release"&&store.Data.SocialCampaigns.Single().Name=="First single"&&File.ReadAllBytes(store.PathFor(artwork.File)).SequenceEqual(new byte[]{1,2,3,4}),"Existing artwork, captions and originals survive backup and restore");
        check(store.Data.VideoPlans.Single().Scenes.Single().DrawingJson.Contains("stroke")&&File.ReadAllBytes(store.PathFor(store.Data.VideoPlans.Single().Assets.Single().File)).SequenceEqual(new byte[]{1,2,3,4}),"Portable backup retains video timestamps, drawings and visual files");
        check(SHA256.HashData(File.ReadAllBytes(store.PathFor(t.File))).SequenceEqual(original),"Preset edits, duplication and backup keep the original WAV byte-for-byte");
        var legacy=Path.Combine(root,"legacy-library");Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy,"library.json"),"{\"version\":1,\"projects\":[],\"writings\":[{\"id\":\"old\",\"title\":\"Keep\",\"text\":\"My words\"}],\"settings\":{}}");
        var upgraded=new LibraryStore(legacy);check(upgraded.Data.Version==13&&upgraded.Data.Writings[0].Text=="My words"&&upgraded.Data.Writings[0].Lines.Count==1,"Version 1 libraries upgrade without losing existing writing");
        upgraded.Save();upgraded.Save();string db=upgraded.PathFor("library.json");File.WriteAllText(db,File.ReadAllText(db).Replace("\"version\":13","\"version\":16"));
        bool rejected=false;try{_=new LibraryStore(legacy);}catch(NotSupportedException){rejected=true;}
        check(rejected&&File.ReadAllText(db).Contains("\"version\":16"),"A future library version cannot silently fall back to an older save");
        var existing=Path.Combine(root,"existing-inspo");Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing,"library.json"),Json.Encode(new LibraryData{Inspirations=[new(){Artist="Private artist",Title="Private song",Lyrics="My saved reference"}]}));
        var retained=new LibraryStore(existing);retained.Save();retained=new LibraryStore(existing);
        check(retained.Data.Inspirations.Count==1&&retained.Data.Inspirations[0].Lyrics=="My saved reference","Updating or reopening First Draft preserves an existing private Inspo library without adding bundled songs");
    }
    static void Producer(string root,Action<bool,string> check)
    {
        var folder=Path.Combine(root,"producer");Directory.CreateDirectory(folder);
        var audio=new AudioData(Enumerable.Repeat(.2f,48000).ToArray(),48000,1);
        var a=new Take{Name="CON: / verse",File="source.wav",Start=.1,Duration=1,TrimStart=.1,TrimEnd=.3,Gain=3,Included=true,Effects=new(){Preset="punchy"}};
        var b=Json.Clone(a);b.Id="b";b.Start=-.1;b.Name=a.Name;
        var excluded=Json.Clone(a);excluded.Id="excluded";excluded.Included=false;
        var deleted=Json.Clone(a);deleted.Id="deleted";deleted.Deleted=true;
        var p=new Project{Name="Producer test",Duration=.5,BeatFile="beat.wav",Takes=[a,b,excluded,deleted]};
        string zipPath=Path.Combine(folder,"vocals.zip");ProducerExport.Write(p,_=>audio,zipPath);
        using(var zip=ZipFile.OpenRead(zipPath))
        {
            var waves=zip.Entries.Where(e=>e.Name.EndsWith(".wav")).ToList();
            check(waves.Count==2&&waves.Select(e=>e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2,"Producer ZIP exports only ticked live takes, with unique safe filenames");
            foreach(var entry in waves)entry.ExtractToFile(Path.Combine(folder,entry.Name));
            var one=AudioData.Load(Path.Combine(folder,waves[0].Name));var two=AudioData.Load(Path.Combine(folder,waves[1].Name));
            check(one.Duration==.5&&two.Duration==.5&&one.Rate==48000,"Every producer WAV starts at zero and has the full song length at 48 kHz");
            check(one.At(.1,0)==0&&one.At(.25,0)==.2f&&one.At(.45,0)==0,"Dry exports honour trim and alignment, ignoring presets and fader gain");
            check(two.At(0,0)==.2f&&two.At(.25,0)==0,"Negative recording offsets export correctly at the start of the song");
            check(zip.GetEntry("timing.json")!=null&&zip.GetEntry("READ ME.txt")!=null,"Producer package includes timing information and import instructions");
        }
        var original=SHA256.HashData(File.ReadAllBytes(zipPath));bool failed=false;
        try{ProducerExport.Write(p,_=>audio,zipPath,_=>throw new IOException("Reference encoder failed"));}catch(IOException){failed=true;}
        check(failed&&SHA256.HashData(File.ReadAllBytes(zipPath)).SequenceEqual(original)&&!Directory.EnumerateFiles(folder,"*.partial*").Any(),"Failed reference export preserves the previous ZIP and cleans partial output");
        var demo=new MixSnapshot(audio,1,[],1);
        ProducerExport.Write(p,_=>audio,zipPath,path=>MainWindow.EncodeMp3(demo,path));
        using(var zip=ZipFile.OpenRead(zipPath))
        {
            string reference=Path.Combine(folder,"reference-check.mp3");zip.GetEntry("Reference.mp3")!.ExtractToFile(reference);
            var decoded=AudioData.Load(reference);
            check(Math.Abs(decoded.Duration-demo.Duration)<.15&&decoded.Samples.All(float.IsFinite),"Producer reference MP3 decodes at the expected duration with valid samples");
        }
        var stereoSamples=new float[44100*2];for(int i=0;i<44100;i++){stereoSamples[i*2]=.1f;stereoSamples[i*2+1]=-.3f;}
        string resampled=Path.Combine(folder,"resampled.wav");
        using(var output=File.Create(resampled))ProducerExport.WriteAligned(output,new AudioData(stereoSamples,44100,2),a,p.Duration);
        var stereo=AudioData.Load(resampled);
        check(stereo.Rate==48000&&stereo.Channels==2&&stereo.At(.25,0)==.1f&&stereo.At(.25,1)==-.3f&&stereo.At(.1,1)==0,"Producer export resamples 44.1 kHz stereo while preserving channels and trim timing");
        check(audio.Samples.All(x=>x==.2f),"Producer export leaves original samples unchanged");
    }
}
