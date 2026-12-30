using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

public sealed record RemoteStudioNativeAsset(string Id,string Kind,string Label,string Path,double Start=0,double SourceOffset=0,double Duration=0,double Gain=1,bool Enabled=true,string Group="");
public sealed record RemoteStudioNativeSession(string Kind,string TargetId,string Title,string AudioPath,double Duration,double Bpm,string Lyrics,string CoverPath="",IReadOnlyList<RemoteStudioNativeAsset>? Assets=null,string MixId="");
public sealed record RemoteStudioNativeApp(string Path,int VersionCode,string VersionName,string ReleaseNotes="");

public sealed class RemoteStudioServer : IDisposable
{
    const string TunnelVersion="2026.8.3";
    const string TunnelUrl="https://github.com/cloudflare/cloudflared/releases/download/2026.8.3/cloudflared-windows-amd64.exe";
    const string TunnelHash="83E726ED18EA78C5AD5213C4C3A3A27051393950D2BC8ED4DE69BEC12D14EAAE";
    readonly TcpListener listener;
    readonly CancellationTokenSource cancel=new();
    readonly string token,assets;
    readonly Action<string> answer;
    readonly Action<string>? activity;
    readonly RemoteStudioNativeSession? nativeSession;
    readonly RemoteStudioNativeApp? nativeApp;
    readonly Func<string,JsonElement,Task<object?>>? nativeApi;
    sealed record ReviewAsset(string Path,bool Private);
    readonly Dictionary<string,ReviewAsset> reviewAssets=new(StringComparer.Ordinal);
    readonly System.Collections.Concurrent.ConcurrentDictionary<TcpClient,byte> clients=new();
    readonly SemaphoreSlim connectionSlots=new(32);
    public TimeSpan RequestReadTimeout { get; init; }=TimeSpan.FromSeconds(15);
    public TimeSpan RequestWriteTimeout { get; init; }=TimeSpan.FromSeconds(30);
    public int ActiveConnections=>clients.Count;
    public Func<string,string,Task<bool>>? ReviewAuthorization { get; set; }
    Process? tunnel;
    ChildProcessJob? tunnelJob;
    readonly object tunnelGate=new();
    CancellationTokenSource? tunnelCancellation;
    string offer="";
    int disposed,tunnelStarting,manifestSeen,instrumentalSeen;
    public string TraceId { get; }=Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
    public string LocalOrigin { get; }
    public string LocalUrl { get; }
    readonly int sessionPort;
    public IReadOnlyList<string> LocalNetworkUrls=>NetworkUrls(sessionPort,token);
    public string Url { get; private set; }="";
    public bool IsRunning => Volatile.Read(ref disposed)==0;
    public string ExploreUrl { get; set; }="";
    public Func<JsonElement,Task<object?>>? ExploreApi { get; set; }
    public int ExpiresMinutes { get; }
    public bool IsPubliclyReachable => IsRunning&&tunnel is {HasExited:false}&&Url!=LocalUrl;

    public RemoteStudioServer(string assets,Action<string> answer,TimeSpan? lifetime=null,RemoteStudioNativeSession? nativeSession=null,Func<string,JsonElement,Task<object?>>? nativeApi=null,RemoteStudioNativeApp? nativeApp=null,Action<string>? activity=null,RemoteStudioPairing? pairing=null)
    {
        if(!Directory.Exists(assets))throw new DirectoryNotFoundException("The phone remote files are missing.");
        this.assets=assets;this.answer=answer;this.activity=activity;this.nativeSession=nativeSession;this.nativeApi=nativeApi;this.nativeApp=nativeApp is not null&&File.Exists(nativeApp.Path)?nativeApp:null;token=Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
        if(pairing is {Port: >0})
        {
            if(pairing.Port>65535||pairing.Token.Length!=36||!pairing.Token.All(Uri.IsHexDigit))throw new InvalidDataException("Invalid remembered phone pairing.");
            token=pairing.Token;
        }
        listener=new(IPAddress.Any,pairing?.Port??0);
        listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;LocalOrigin=$"http://{IPAddress.Loopback}:{port}";LocalUrl=$"{LocalOrigin}/{token}/";sessionPort=port;Url=LocalNetworkUrls.FirstOrDefault()??LocalUrl;
        if(pairing is not null){pairing.Port=port;pairing.Token=token;}
        ExpiresMinutes=pairing is null?120:0;
        AppLog.Write("pocket-session",$"listen trace={TraceId} lanAddresses={LocalNetworkUrls.Count} native={nativeSession is not null}");
        _=Task.Run(AcceptLoop);_=Task.Run(async()=>{try{await Task.Delay(lifetime??(pairing is null?TimeSpan.FromHours(2):Timeout.InfiniteTimeSpan),cancel.Token);Dispose();}catch(OperationCanceledException){}});
    }

    public async Task StartTunnel(Action<string> progress,CancellationToken cancellationToken=default)
    {
        CancellationTokenSource opening;
        lock(tunnelGate){if(tunnelStarting!=0)return;tunnelStarting=1;tunnelCancellation=opening=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,cancel.Token);}
        cancellationToken=opening.Token;
        try
        {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Remote");Directory.CreateDirectory(root);
        string executable=Path.Combine(root,$"cloudflared-{TunnelVersion}.exe");
        if(!File.Exists(executable)||Hash(executable)!=TunnelHash)
        {
            progress("Preparing the secure phone connection…");string partial=executable+".partial";try
            {
                using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(10)};using var response=await client.GetAsync(TunnelUrl,HttpCompletionOption.ResponseHeadersRead,cancellationToken);response.EnsureSuccessStatusCode();
                await using(var input=await response.Content.ReadAsStreamAsync(cancellationToken))await using(var output=new FileStream(partial,FileMode.Create,FileAccess.Write,FileShare.None,65536,true))await input.CopyToAsync(output,cancellationToken);
                if(Hash(partial)!=TunnelHash)throw new InvalidDataException("The secure phone connector failed its security check.");File.Move(partial,executable,true);
            }
            finally{try{File.Delete(partial);}catch{}}
        }
        progress("Opening a private phone session…");var ready=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);var registered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add("tunnel");start.ArgumentList.Add("--no-autoupdate");start.ArgumentList.Add("--url");start.ArgumentList.Add(LocalOrigin);
        lock(tunnelGate){cancellationToken.ThrowIfCancellationRequested();tunnel=Process.Start(start)??throw new InvalidOperationException("The secure phone connector could not start.");}
        try{tunnelJob=ChildProcessJob.Attach(tunnel);}catch{/* Explicit disposal still stops the connector on systems that reject nested jobs. */}
        async Task Read(StreamReader reader){while(await reader.ReadLineAsync(cancellationToken) is { } line){var match=Regex.Match(line,@"https://[a-z0-9-]+\.trycloudflare\.com",RegexOptions.IgnoreCase);if(match.Success)ready.TrySetResult(match.Value.TrimEnd('/'));if(line.Contains("Registered tunnel connection",StringComparison.OrdinalIgnoreCase))registered.TrySetResult();}}
        _=Task.Run(()=>Read(tunnel.StandardOutput),cancellationToken);_=Task.Run(()=>Read(tunnel.StandardError),cancellationToken);
        tunnel.EnableRaisingEvents=true;tunnel.Exited+=(_,_)=>{var error=new InvalidOperationException("The secure phone connector stopped before pairing was ready.");ready.TrySetException(error);registered.TrySetException(error);};
        string origin;using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,cancel.Token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(35));try{origin=await ready.Task.WaitAsync(timeout.Token);await registered.Task.WaitAsync(timeout.Token);}catch(OperationCanceledException){throw new InvalidOperationException("The secure phone connection took too long. Check the internet connection and try again.");}
        }
        string publicUrl=origin+$"/{token}/";lock(tunnelGate){cancellationToken.ThrowIfCancellationRequested();Url=publicUrl;}progress("Checking the internet fallback…");
        await WaitUntilReachable(publicUrl,cancellationToken:cancellationToken);progress("First Draft Pocket ready locally and over the internet.");
        }
        catch{lock(tunnelGate){if(ReferenceEquals(tunnelCancellation,opening))StopTunnel();}throw;}
    }

    public void StopTunnel()
    {
        lock(tunnelGate)
        {
            tunnelCancellation?.Cancel();tunnelCancellation=null;tunnelStarting=0;
            try{if(tunnel is {HasExited:false})tunnel.Kill(true);}catch(InvalidOperationException){}
            tunnel?.Dispose();tunnel=null;tunnelJob?.Dispose();tunnelJob=null;Url=LocalNetworkUrls.FirstOrDefault()??LocalUrl;
        }
    }

    internal static async Task<bool> WaitUntilReachable(string url,Func<CancellationToken,Task<bool>>? probe=null,TimeSpan? timeout=null,TimeSpan? retryDelay=null,CancellationToken cancellationToken=default)
    {
        probe??=async token=>
        {
            string host=Uri.EscapeDataString(new Uri(url).Host);using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(4)};
            using var request=new HttpRequestMessage(HttpMethod.Get,$"https://cloudflare-dns.com/dns-query?name={host}&type=A");request.Headers.Accept.ParseAdd("application/dns-json");
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);if(!response.IsSuccessStatusCode)return false;
            using var json=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
            return json.RootElement.TryGetProperty("Status",out var status)&&status.GetInt32()==0&&json.RootElement.TryGetProperty("Answer",out var answers)&&answers.GetArrayLength()>0;
        };
        DateTime deadline=DateTime.UtcNow+(timeout??TimeSpan.FromSeconds(12));TimeSpan delay=retryDelay??TimeSpan.FromMilliseconds(650);
        while(true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try{if(await probe(cancellationToken))return true;}catch(Exception error)when(error is HttpRequestException or SocketException or TaskCanceledException){}
            if(DateTime.UtcNow>=deadline)return false;
            await Task.Delay(delay,cancellationToken);
        }
    }

    public void SetOffer(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>1_000_000)throw new InvalidDataException("The phone pairing offer was invalid.");
        lock(this)offer=value;
    }

    public string AddReviewAsset(string id,string path)
        =>AddReviewAsset(id,path,false);
    public string AddPrivateReviewAsset(string id,string path)
        =>AddReviewAsset(id,path,true);
    string AddReviewAsset(string id,string path,bool isPrivate)
    {
        if(!File.Exists(path))throw new FileNotFoundException("The take review audio is missing.",path);
        string safe=Regex.Replace(id,"[^A-Za-z0-9_-]","");if(safe.Length is <8 or >120)throw new InvalidDataException("Invalid take review ID.");
        lock(reviewAssets)reviewAssets[safe]=new(path,isPrivate);return "api/review/"+safe;
    }
    public void RemoveReviewAsset(string id){lock(reviewAssets)reviewAssets.Remove(id);}
    public async Task<string?> AuthorizedReviewPath(string id,string session)
    {
        ReviewAsset? asset;lock(reviewAssets)reviewAssets.TryGetValue(id,out asset);
        if(asset==null||(asset.Private||id.StartsWith("showcase-",StringComparison.Ordinal))&&(ReviewAuthorization==null||!await ReviewAuthorization(id,session)))return null;
        lock(reviewAssets)return reviewAssets.TryGetValue(id,out var current)&&current==asset&&File.Exists(asset.Path)?asset.Path:null;
    }

    async Task AcceptLoop()
    {
        while(!cancel.IsCancellationRequested)
        {
            try{await connectionSlots.WaitAsync(cancel.Token);}catch(OperationCanceledException){break;}
            TcpClient client;
            try{client=await listener.AcceptTcpClientAsync(cancel.Token);}
            catch(Exception e)when(e is OperationCanceledException or ObjectDisposedException or SocketException){connectionSlots.Release();if(cancel.IsCancellationRequested)break;throw;}
            clients[client]=0;
            _=Task.Run(async()=>{try{await Serve(client);}finally{clients.TryRemove(client,out _);connectionSlots.Release();}});
        }
    }

    async Task Serve(TcpClient client)
    {
        using(client)
        {
            string clientRoute=ClientRoute(client);
            using var stream=new DeadlineStream(client.GetStream(),cancel.Token,RequestReadTimeout,RequestWriteTimeout);
            try
            {
            var header=new byte[16384];int used=0,split=-1;
            while(used<header.Length){int n=await stream.ReadAsync(header.AsMemory(used,header.Length-used),cancel.Token);if(n==0)return;used+=n;split=HeaderEnd(header,used);if(split>=0)break;}
            if(split<0){await Error(stream,431,"Request too large");return;}string head=Encoding.ASCII.GetString(header,0,split),first=head.Split("\r\n")[0];var request=first.Split(' ');if(request.Length<2){await Error(stream,400,"Bad request");return;}
            string method=request[0],target=request[1],path=target.Split('?',2)[0],query=target.Contains('?')?target[(target.IndexOf('?')+1)..]:"",prefix=$"/{token}/";if(!path.StartsWith(prefix,StringComparison.Ordinal)){await Error(stream,404,"This phone session has expired.");return;}
            string relative=path[prefix.Length..];
            stream.BeginBody();if(method=="GET")stream.FinishReading();
            if(method=="GET"&&relative=="api/manifest"&&nativeSession is not null)
            {
                if(Interlocked.Exchange(ref manifestSeen,1)==0){AppLog.Write("pocket-session",$"manifest trace={TraceId} route={clientRoute} kind={nativeSession.Kind} target={Short(nativeSession.TargetId)}");activity?.Invoke("First Draft Pocket found · checking this project…");}
                var audioInfo=new FileInfo(nativeSession.AudioPath);if(!audioInfo.Exists){await Error(stream,404,"The instrumental is no longer available.");return;}
                bool quick=query=="quick=1"&&nativeSession.Kind=="record";
                var appInfo=quick||nativeApp is null?null:new FileInfo(nativeApp.Path);
                var cover=File.Exists(nativeSession.CoverPath)?new FileInfo(nativeSession.CoverPath):null;
                var sessionAssets=(quick?Array.Empty<RemoteStudioNativeAsset>():nativeSession.Assets??[]).Where(x=>File.Exists(x.Path)).Select(x=>new{id=x.Id,kind=x.Kind,label=x.Label,url=$"api/assets/{Uri.EscapeDataString(x.Id)}",bytes=new FileInfo(x.Path).Length,sha256=Hash(x.Path).ToLowerInvariant(),start=x.Start,sourceOffset=x.SourceOffset,duration=x.Duration,gain=x.Gain,enabled=x.Enabled,group=x.Group}).ToArray();
                await JsonResponse(stream,new{protocol=2,exploreUrl=ExploreUrl,deferredMix=quick,mixId=nativeSession.MixId,sessionKind=nativeSession.Kind,targetId=nativeSession.TargetId,title=nativeSession.Title,duration=nativeSession.Duration,bpm=nativeSession.Bpm,lyrics=nativeSession.Lyrics,localUrls=LocalNetworkUrls,instrumentalUrl="api/instrumental",instrumentalBytes=audioInfo.Length,instrumentalSha256=MediaHash(nativeSession.AudioPath),coverUrl=cover is null?"":"api/cover",coverBytes=cover?.Length??0,coverSha256=cover is null?"":Hash(cover.FullName).ToLowerInvariant(),assets=sessionAssets,pocketAppUrl=appInfo is null?"":"api/pocket-app",pocketAppBytes=appInfo?.Length??0,pocketAppSha256=appInfo is null?"":Hash(appInfo.FullName).ToLowerInvariant(),pocketAppVersionCode=nativeApp?.VersionCode??0,pocketAppVersionName=nativeApp?.VersionName??"",takeChunkBytes=512*1024,expiresMinutes=ExpiresMinutes});return;
            }
            if(method=="GET"&&relative=="api/ping"){await JsonResponse(stream,new{ok=true,exploreUrl=ExploreUrl,localUrls=LocalNetworkUrls});return;}
            if(method=="GET"&&relative=="api/app-update")
            {
                var app=nativeApp is not null&&File.Exists(nativeApp.Path)?nativeApp:null;
                await JsonResponse(stream,new{protocol=2,pocketAppUrl=app is null?"":"api/pocket-app",pocketAppBytes=app is null?0:new FileInfo(app.Path).Length,pocketAppSha256=app is null?"":MediaHash(app.Path),pocketAppVersionCode=app?.VersionCode??0,pocketAppVersionName=app?.VersionName??"",pocketAppReleaseNotes=app?.ReleaseNotes??""});return;
            }
            if(method=="POST"&&relative=="api/explore"&&ExploreApi is not null)
            {
                var json=await RequestJson(stream,header,used,split,head,1100000);
                try{await JsonResponse(stream,new{result=await ExploreApi(json).WaitAsync(cancel.Token)});}
                catch(Exception error)when(error is InvalidOperationException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or CryptographicException){await JsonResponse(stream,new{error=error.Message});}return;
            }
            if(nativeApi is not null&&nativeSession?.Kind=="record"&&method=="POST"&&relative=="api/stash")
            {
                var json=await RequestJson(stream,header,used,split,head,4*1024*1024);
                var result=await nativeApi("remoteStash",json).WaitAsync(cancel.Token);
                await JsonResponse(stream,result??new{});return;
            }
            if(nativeApi is not null&&nativeSession?.Kind=="record"&&method=="POST"&&relative=="api/studio")
            {
                var json=await RequestJson(stream,header,used,split,head,4096);
                var result=await nativeApi("remoteStudioState",json).WaitAsync(cancel.Token);
                await JsonResponse(stream,result??new{});return;
            }
            if(nativeApi is not null&&method=="GET"&&relative=="api/transport")
            {
                using var empty=JsonDocument.Parse("{}");var result=await nativeApi("remoteRecordTransport",empty.RootElement.Clone()).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{revision=0});return;
            }
            if(method=="GET"&&relative=="api/instrumental"&&nativeSession is not null)
            {
                if(Interlocked.Exchange(ref instrumentalSeen,1)==0){AppLog.Write("pocket-session",$"instrumental trace={TraceId} route={clientRoute} bytes={new FileInfo(nativeSession.AudioPath).Length}");activity?.Invoke("First Draft Pocket is caching the instrumental…");}
                await FileResponse(stream,nativeSession.AudioPath,head,cancel.Token);return;
            }
            if(method=="GET"&&relative=="api/cover"&&nativeSession is not null&&File.Exists(nativeSession.CoverPath))
            {
                await FileResponse(stream,nativeSession.CoverPath,head,cancel.Token);return;
            }
            if(method=="GET"&&relative.StartsWith("api/assets/",StringComparison.Ordinal)&&nativeSession is not null)
            {
                string id=Uri.UnescapeDataString(relative["api/assets/".Length..]);var asset=(nativeSession.Assets??[]).FirstOrDefault(x=>x.Id==id&&File.Exists(x.Path));if(asset is null){await Error(stream,404,"That First Draft Pocket asset is no longer available.");return;}await FileResponse(stream,asset.Path,head,cancel.Token);return;
            }
            if(method=="GET"&&relative.StartsWith("api/review/",StringComparison.Ordinal))
            {
                string id=relative["api/review/".Length..];ReviewAsset? asset;lock(reviewAssets)reviewAssets.TryGetValue(id,out asset);
                if(asset is null||!File.Exists(asset.Path)){await Error(stream,404,"That take review is no longer available.");return;}
                if(asset.Private||id.StartsWith("showcase-",StringComparison.Ordinal))
                {
                    string bearer=head.Split("\r\n").FirstOrDefault(l=>l.StartsWith("Authorization: Bearer ",StringComparison.OrdinalIgnoreCase))?[22..].Trim()??"";
                    bool allowed=false;try{if(ReviewAuthorization!=null)allowed=await ReviewAuthorization(id,bearer).WaitAsync(cancel.Token);}catch(UnauthorizedAccessException){}
                    if(!allowed){await Error(stream,403,"Sign in as the artist to play this private preview.");return;}
                }
                lock(reviewAssets)if(!reviewAssets.ContainsKey(id))asset=null;
                if(asset is null){await Error(stream,404,"That take review is no longer available.");return;}
                await FileResponse(stream,asset.Path,head,cancel.Token);return;
            }
            if(method=="GET"&&relative=="api/pocket-app"&&nativeApp is not null)
            {
                await FileResponse(stream,nativeApp.Path,head,cancel.Token);return;
            }
            if(nativeApi is not null&&method=="POST"&&relative=="api/takes/begin")
            {
                var json=await RequestJson(stream,header,used,split,head,1024*1024);
                if(nativeSession?.Kind=="record"&&(!json.TryGetProperty("targetId",out var song)||song.GetString()!=nativeSession.TargetId&&!json.TryGetProperty("beatHash",out _)))
                {
                    await Error(stream,409,"Reopen the original song in Studio to sync this take.");
                    return;
                }
                var result=await nativeApi("remoteTakeBegin",json).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{ok=true});return;
            }
            if(nativeApi is not null&&method=="POST"&&relative=="api/control")
            {
                var json=await RequestJson(stream,header,used,split,head,16*1024);var result=await nativeApi("remoteRecordControl",json).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{ok=true});return;
            }
            if(nativeApi is not null&&method=="POST"&&relative=="api/mix")
            {
                var json=await RequestJson(stream,header,used,split,head,8*1024);var result=await nativeApi("remoteMix",json).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{assets=Array.Empty<object>()});return;
            }
            if(nativeApi is not null&&method=="POST"&&relative=="api/profile/challenge")
            {
                var json=await RequestJson(stream,header,used,split,head,8*1024);var result=await nativeApi("remoteProfileChallenge",json).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{error="Profile unavailable"});return;
            }
            if(nativeApi is not null&&method=="POST"&&(relative=="api/profile/google/challenge"||relative=="api/profile/google/login"))
            {
                var json=await RequestJson(stream,header,used,split,head,20*1024);
                var result=await nativeApi(relative.EndsWith("challenge")?"remoteGoogleChallenge":"remoteGoogleLogin",json).WaitAsync(cancel.Token);
                await JsonResponse(stream,result??new{error="Google sign-in unavailable"});return;
            }
            if(nativeApi is not null&&method=="POST"&&relative=="api/profile/login")
            {
                var json=await RequestJson(stream,header,used,split,head,16*1024);var result=await nativeApi("remoteProfileLogin",json).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{error="Profile unavailable"});return;
            }
            if(nativeApi is not null&&method=="PUT"&&relative.StartsWith("api/takes/",StringComparison.Ordinal)&&relative.EndsWith("/chunk",StringComparison.Ordinal))
            {
                string id=relative["api/takes/".Length..^"/chunk".Length];if(!Regex.IsMatch(id,"^[A-Za-z0-9_-]{8,80}$")){await Error(stream,400,"Invalid take ID");return;}
                int length=ContentLength(head);if(length is <=0 or >512*1024){await Error(stream,400,"Invalid take chunk");return;}byte[] body=await RequestBody(stream,header,used,split,length);
                long offset=0;foreach(var pair in query.Split('&',StringSplitOptions.RemoveEmptyEntries)){var bits=pair.Split('=',2);if(bits.Length==2&&bits[0]=="offset")long.TryParse(Uri.UnescapeDataString(bits[1]),out offset);}
                using var document=JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(new{uploadId=id,offset,data=Convert.ToBase64String(body)}));var result=await nativeApi("remoteTakeChunk",document.RootElement.Clone()).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{ok=true});return;
            }
            if(nativeApi is not null&&method=="POST"&&relative.StartsWith("api/takes/",StringComparison.Ordinal)&&relative.EndsWith("/finish",StringComparison.Ordinal))
            {
                // Some clients send the empty JSON body separately from the headers.
                // Closing a socket with unread data can reset an otherwise valid receipt.
                int length=ContentLength(head);
                if(length is <0 or >16384){await Error(stream,400,"Invalid finish request");return;}
                await RequestBody(stream,header,used,split,length);
                string id=relative["api/takes/".Length..^"/finish".Length];if(!Regex.IsMatch(id,"^[A-Za-z0-9_-]{8,80}$")){await Error(stream,400,"Invalid take ID");return;}
                using var document=JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(new{uploadId=id}));var result=await nativeApi("remoteTakeFinish",document.RootElement.Clone()).WaitAsync(cancel.Token);await JsonResponse(stream,result??new{ok=true});return;
            }
            if(method=="GET"&&relative=="signal/offer"){string current;lock(this)current=offer;if(current.Length==0){await Response(stream,204,"No Content","application/json",[],"Cache-Control: no-store\r\n");return;}await JsonResponse(stream,new{offer=current});return;}
            if(method=="POST"&&relative=="signal/answer")
            {
                int length=ContentLength(head);if(length is <=0 or >1_000_000){await Error(stream,400,"Invalid answer");return;}byte[] body=await RequestBody(stream,header,used,split,length);
                using var json=JsonDocument.Parse(body);string value=json.RootElement.GetProperty("answer").GetString()??"";if(value.Length is 0 or >1_000_000){await Error(stream,400,"Invalid answer");return;}answer(value);await JsonResponse(stream,new{ok=true});return;
            }
            if(method!="GET"){await Error(stream,405,"Method not allowed");return;}
            string file=relative switch{""=>"index.html","manifest.webmanifest"=>"manifest.webmanifest","app.js"=>"app.js","capture-worklet.js"=>"capture-worklet.js","style.css"=>"style.css","icon.svg"=>"icon.svg",_=>""};if(file.Length==0){await Error(stream,404,"Not found");return;}
            string full=Path.Combine(assets,file);if(!File.Exists(full)){await Error(stream,404,"Not found");return;}string type=Path.GetExtension(file) switch{".html"=>"text/html; charset=utf-8",".js"=>"text/javascript; charset=utf-8",".css"=>"text/css; charset=utf-8",".webmanifest"=>"application/manifest+json",".json"=>"application/json",".svg"=>"image/svg+xml",".png"=>"image/png",_=>"application/octet-stream"};
            byte[] data=await File.ReadAllBytesAsync(full,cancel.Token);await Response(stream,200,"OK",type,data,"Cache-Control: no-store\r\nContent-Security-Policy: default-src 'self'; connect-src 'self'; img-src 'self' data:; media-src 'self' blob:; style-src 'self'; script-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'\r\nPermissions-Policy: microphone=(self)\r\nReferrer-Policy: no-referrer\r\n");
            }
            catch(OperationCanceledException){}catch(IOException error){AppLog.Write("pocket-request",$"io trace={TraceId} route={clientRoute} message={error.Message}");}catch(SocketException error){AppLog.Write("pocket-request",$"socket trace={TraceId} route={clientRoute} code={error.SocketErrorCode}");}catch(JsonException error){AppLog.Write("pocket-request",$"invalid-json trace={TraceId} route={clientRoute} message={error.Message}");try{await Error(stream,400,"Invalid JSON");}catch{}}catch(Exception error)when(error is InvalidDataException or InvalidOperationException or ArgumentException){AppLog.Error("pocket-request:"+TraceId,error);try{await Error(stream,409,error.Message);}catch{}}catch(Exception error){AppLog.Error("phone-session:"+TraceId,error);try{await Error(stream,500,"The desktop could not complete that phone request. Retry it safely.");}catch{}}
        }
    }

    static int HeaderEnd(byte[] data,int length){for(int i=3;i<length;i++)if(data[i-3]==13&&data[i-2]==10&&data[i-1]==13&&data[i]==10)return i-3;return -1;}
    static int ContentLength(string header){foreach(string line in header.Split("\r\n"))if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)&&int.TryParse(line[15..].Trim(),out int value))return value;return 0;}
    static async Task<byte[]> RequestBody(DeadlineStream stream,byte[] header,int used,int split,int length)
    {
        var body=new byte[length];int copied=Math.Min(length,used-(split+4));if(copied>0)Array.Copy(header,split+4,body,0,copied);while(copied<length){int n=await stream.ReadAsync(body.AsMemory(copied,length-copied));if(n==0)break;copied+=n;}if(copied!=length)throw new InvalidDataException("The phone request was incomplete.");stream.FinishReading();return body;
    }
    static async Task<JsonElement> RequestJson(DeadlineStream stream,byte[] header,int used,int split,string head,int limit)
    {
        int length=ContentLength(head);if(length is <=0||length>limit)throw new InvalidDataException("The phone request was invalid.");byte[] body=await RequestBody(stream,header,used,split,length);using var json=JsonDocument.Parse(body);return json.RootElement.Clone();
    }
    // Audio is immutable in normal use. Invalidate on replacement or edit.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,(long Size,long Modified,string Digest)> mediaHashes=new();
    internal static string MediaHash(string path)
    {
        var file=new FileInfo(path);
        long length=file.Length,modified=file.LastWriteTimeUtc.Ticks;
        if(mediaHashes.TryGetValue(path,out var hit)&&hit.Size==length&&hit.Modified==modified)return hit.Digest;
        string digest=Hash(path).ToLowerInvariant();
        if(mediaHashes.Count>=512)mediaHashes.Clear();
        mediaHashes[path]=(length,modified,digest);
        return digest;
    }
    static string Hash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input));}
    static IReadOnlyList<string> NetworkUrls(int port,string token)
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(adapter=>adapter.OperationalStatus==OperationalStatus.Up&&adapter.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel&&IsPhysicalNetwork(adapter))
                .OrderByDescending(adapter=>adapter.NetworkInterfaceType==NetworkInterfaceType.Wireless80211).ThenByDescending(adapter=>adapter.Speed)
                .SelectMany(adapter=>adapter.GetIPProperties().UnicastAddresses).Select(address=>address.Address)
                .Where(address=>address.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(address)&&!address.ToString().StartsWith("169.254.",StringComparison.Ordinal))
                .Select(address=>$"http://{address}:{port}/{token}/").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch{return [];}
    }
    static bool IsPhysicalNetwork(NetworkInterface adapter)
    {
        string value=(adapter.Name+" "+adapter.Description).ToLowerInvariant();return !new[]{"virtual","hyper-v","vmware","vethernet","wsl","docker","bluetooth","loopback","vpn"}.Any(value.Contains);
    }
    static string ClientRoute(TcpClient client)
    {
        if(client.Client.RemoteEndPoint is not IPEndPoint endpoint)return "unknown";var address=endpoint.Address;if(IPAddress.IsLoopback(address))return "loopback";byte[] bytes=address.GetAddressBytes();bool local=address.AddressFamily==AddressFamily.InterNetwork&&(bytes[0]==10||bytes[0]==192&&bytes[1]==168||bytes[0]==172&&bytes[1]>=16&&bytes[1]<=31);return local?"local":"relay";
    }
    static string Short(string value)=>value.Length<=8?value:value[..8];
    static Task JsonResponse(DeadlineStream stream,object value)=>Response(stream,200,"OK","application/json; charset=utf-8",Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)),"Cache-Control: no-store\r\n");
    static Task Error(DeadlineStream stream,int code,string message)=>Response(stream,code,code==404?"Not Found":"Error","text/plain; charset=utf-8",Encoding.UTF8.GetBytes(message),"Cache-Control: no-store\r\n");
    static async Task Response(DeadlineStream stream,int code,string reason,string type,byte[] data,string extra){byte[] head=Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {reason}\r\nContent-Type: {type}\r\nContent-Length: {data.Length}\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n{extra}\r\n");await stream.WriteAsync(head);if(data.Length>0)await stream.WriteAsync(data);}
    static async Task FileResponse(DeadlineStream stream,string path,string requestHeader,CancellationToken token)
    {
        var file=new FileInfo(path);long start=0,end=file.Length-1;bool partial=false;
        foreach(string line in requestHeader.Split("\r\n"))if(line.StartsWith("Range:",StringComparison.OrdinalIgnoreCase))
        {
            var match=Regex.Match(line[6..].Trim(),@"^bytes=(\d*)-(\d*)$",RegexOptions.IgnoreCase);
            bool valid=match.Success&&file.Length>0;
            if(valid&&match.Groups[1].Value.Length==0)
            {
                valid=long.TryParse(match.Groups[2].Value,out long suffix)&&suffix>0;
                if(valid)start=Math.Max(0,file.Length-suffix);
            }
            else if(valid)
            {
                valid=long.TryParse(match.Groups[1].Value,out start)&&start<file.Length;
                if(match.Groups[2].Value.Length>0)valid&=long.TryParse(match.Groups[2].Value,out end)&&end>=start;
                end=Math.Min(end,file.Length-1);
            }
            if(!valid){await Response(stream,416,"Range Not Satisfiable","text/plain",[],$"Content-Range: bytes */{file.Length}\r\n");return;}
            partial=true;break;
        }
        long length=Math.Max(0,end-start+1);string type=Path.GetExtension(path).ToLowerInvariant() switch{".mp3"=>"audio/mpeg",".wav"=>"audio/wav",".m4a"=>"audio/mp4",".aac"=>"audio/aac",".flac"=>"audio/flac",".ogg"=>"audio/ogg",".apk"=>"application/vnd.android.package-archive",".zip"=>"application/zip",".png"=>"image/png",".jpg" or ".jpeg"=>"image/jpeg",_=>"application/octet-stream"};string range=partial?$"Content-Range: bytes {start}-{end}/{file.Length}\r\n":"";
        byte[] response=Encoding.ASCII.GetBytes($"HTTP/1.1 {(partial?206:200)} {(partial?"Partial Content":"OK")}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nAccept-Ranges: bytes\r\nConnection: close\r\nCache-Control: private, no-store\r\n{range}\r\n");await stream.WriteAsync(response,token);
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);input.Position=start;byte[] buffer=new byte[65536];long remaining=length;while(remaining>0){int read=await input.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,remaining)),token);if(read==0)break;await stream.WriteAsync(buffer.AsMemory(0,read),token);remaining-=read;}
    }

    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;AppLog.Write("pocket-session",$"stop trace={TraceId}");cancel.Cancel();listener.Stop();foreach(var client in clients.Keys)client.Dispose();StopTunnel();
    }
}
