using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MusicLab;

public sealed record PhoneShareDocument(string Title,string Text);

public sealed class PhoneShareServer : IDisposable
{
    readonly TcpListener listener=new(IPAddress.Any,0);
    readonly CancellationTokenSource cancel=new();
    readonly string file,token,filePath;
    readonly PhoneShareDocument? document;
    readonly Action<string>? status;
    int disposed,downloads,connections;
    public string Url { get; private set; }="";
    public string LoopbackUrl { get; private set; }="";
    public string LoopbackDownloadUrl { get; private set; }="";
    public IReadOnlyList<string> Urls { get; private set; }=[];

    public PhoneShareServer(string file,string downloadName,Action<string>? status=null,TimeSpan? lifetime=null,IReadOnlyList<IPAddress>? advertisedAddresses=null)
        :this(file,downloadName,null,status,lifetime,advertisedAddresses){}

    public PhoneShareServer(PhoneShareDocument document,Action<string>? status=null,TimeSpan? lifetime=null,IReadOnlyList<IPAddress>? advertisedAddresses=null)
        :this("",document.Title,document,status,lifetime,advertisedAddresses){}

    PhoneShareServer(string file,string downloadName,PhoneShareDocument? document,Action<string>? status,TimeSpan? lifetime,IReadOnlyList<IPAddress>? advertisedAddresses)
    {
        if(document==null)
        {
            if(!File.Exists(file))throw new FileNotFoundException("The shared file was not created.",file);
            if(new FileInfo(file).Length==0)throw new InvalidDataException("The shared file is empty.");
        }
        else if(string.IsNullOrWhiteSpace(document.Text))throw new InvalidDataException("Write something before sharing these lyrics.");
        else if(document.Title.Length>500||document.Text.Length>1_000_000)throw new InvalidDataException("This writing is too large to share safely.");
        this.file=file;this.document=document;this.status=status;token=Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
        var safe=string.Concat(downloadName.Where(c=>!Path.GetInvalidFileNameChars().Contains(c))).Trim();
        if(string.IsNullOrWhiteSpace(safe))safe="First Draft demo.mp3";
        if(!safe.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase))safe+=".mp3";
        filePath=document==null?$"/{token}/{Uri.EscapeDataString(safe)}":"";
        listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;
        LoopbackUrl=$"http://{IPAddress.Loopback}:{port}/{token}/";
        LoopbackDownloadUrl=document==null?$"http://{IPAddress.Loopback}:{port}{filePath}":LoopbackUrl;
        Urls=(advertisedAddresses??LocalAddresses()).Select(ip=>$"http://{ip}:{port}/{token}/").ToArray();
        if(Urls.Count==0){Dispose();throw new InvalidOperationException("Connect this PC to Wi-Fi or Ethernet, then try Send to phone again.");}
        Url=Urls[0];
        _=Task.Run(AcceptLoop);
        _=Task.Run(async()=>{try{await Task.Delay(lifetime??TimeSpan.FromMinutes(15),cancel.Token);Stop("expired");}catch(OperationCanceledException){}});
    }

    public static IReadOnlyList<IPAddress> LocalAddresses()
    {
        var candidates=new List<(IPAddress Address,int Priority)>();
        foreach(var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(network.OperationalStatus!=OperationalStatus.Up||network.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)continue;
            var words=(network.Name+" "+network.Description).ToLowerInvariant();
            if(words.Contains("virtual")||words.Contains("vpn")||words.Contains("hyper-v")||words.Contains("wsl")||words.Contains("docker"))continue;
            var properties=network.GetIPProperties();
            bool gateway=properties.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&!g.Address.Equals(IPAddress.Any));
            int priority=(network.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?0:network.NetworkInterfaceType==NetworkInterfaceType.Ethernet?1:2)+(gateway?0:10);
            foreach(var item in properties.UnicastAddresses)
                if(item.Address.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(item.Address)&&!item.Address.ToString().StartsWith("169.254."))candidates.Add((item.Address,priority));
        }
        // Pair on the local network, even when the PC has no route to the internet.
        return candidates.OrderBy(x=>x.Priority).Select(x=>x.Address).Distinct().ToArray();
    }

    async Task AcceptLoop()
    {
        while(!cancel.IsCancellationRequested)
        {
            try{var client=await listener.AcceptTcpClientAsync(cancel.Token);_ = Task.Run(()=>Serve(client));}
            catch(OperationCanceledException){break;}catch(ObjectDisposedException){break;}catch(SocketException)when(cancel.IsCancellationRequested){break;}
        }
    }
    async Task Serve(TcpClient client)
    {
        using(client)
        {
            try
            {
                client.ReceiveTimeout=10000;client.SendTimeout=30000;using var stream=client.GetStream();
                var header=new byte[8192];int used=0;
                while(used<header.Length)
                {
                    int n=await stream.ReadAsync(header.AsMemory(used,header.Length-used),cancel.Token);if(n==0)return;used+=n;
                    if(used>=4&&Encoding.ASCII.GetString(header,0,used).Contains("\r\n\r\n",StringComparison.Ordinal))break;
                }
                var lines=Encoding.ASCII.GetString(header,0,used).Split("\r\n");var request=lines[0].Split(' ');
                if(request.Length<2||request[0] is not ("GET" or "HEAD")){await Error(stream,405,"Method not allowed");return;}
                var targetParts=request[1].Split('?',2);string target=targetParts[0];bool head=request[0]=="HEAD";
                if(target==$"/{token}/"||target==$"/{token}"){await Page(stream,head);return;}
                if(document==null&&target==filePath){bool attachment=targetParts.Length==1||!targetParts[1].Split('&').Contains("listen=1",StringComparer.Ordinal);await SendFile(stream,head,lines,attachment);return;}
                await Error(stream,404,"This share link is invalid or has expired.");
            }
            catch(OperationCanceledException){}catch(IOException){}catch(SocketException){}
        }
    }
    async Task Page(NetworkStream stream,bool head)
    {
        if(document!=null){await DocumentPage(stream,head);return;}
        string name=WebUtility.HtmlEncode(Path.GetFileName(Uri.UnescapeDataString(filePath)));
        string audioPreview="<audio controls loop preload=metadata src='"+filePath+"?listen=1'></audio><small class=repeat>Loop is on for practice.</small>";
        string html="<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'><meta name=referrer content=no-referrer><title>First Draft</title><style>body{margin:0;background:#111;color:#f5f5f5;font:16px system-ui;display:grid;min-height:100vh;place-items:center}.card{width:min(420px,calc(100% - 40px));background:#1b1b1d;border:1px solid #3b3b40;border-radius:20px;padding:28px;box-shadow:0 22px 70px #0008}small{color:#aaa}h1{font-size:24px;margin:9px 0 4px}a{display:block;box-sizing:border-box;width:100%;text-align:center;text-decoration:none;border:0;border-radius:12px;padding:15px;margin-top:22px;background:#6840a0;color:white;font-weight:700;font:inherit}.listen{background:transparent;border:1px solid #555}.mark{letter-spacing:2px;font-size:12px}audio{display:block;width:100%;margin-top:22px}.repeat{display:block;margin-top:6px;text-align:center}</style><main class=card><div class=mark>First Draft</div><h1>"+name+"</h1><small>Shared directly from your PC over local Wi-Fi.</small>"+audioPreview+"<a href='"+filePath+"' download>Download MP3</a><a class=listen href='"+filePath+"?listen=1'>Open audio</a><p><small>Keep First Draft open until the download finishes.</small></p></main>";
        await Response(stream,200,"OK","text/html; charset=utf-8",Encoding.UTF8.GetBytes(html),head,"Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; media-src 'self'\r\nCache-Control: no-store\r\n");
    }
    async Task DocumentPage(NetworkStream stream,bool head)
    {
        var content=new StringBuilder();
        foreach(string raw in document!.Text.Replace("\r\n","\n").Replace('\r','\n').Split('\n'))
        {
            string line=raw.TrimEnd();if(string.IsNullOrWhiteSpace(line)){content.Append("<div class=gap></div>");continue;}
            string trimmed=line.TrimStart(),encoded=WebUtility.HtmlEncode(line);
            if(trimmed.StartsWith("# "))content.Append("<h2>").Append(WebUtility.HtmlEncode(trimmed[2..])).Append("</h2>");
            else if(trimmed.StartsWith('[')&&trimmed.EndsWith(']'))content.Append("<h2>").Append(encoded).Append("</h2>");
            else content.Append("<p>").Append(encoded).Append("</p>");
        }
        string title=WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(document.Title)?"Untitled writing":document.Title.Trim());
        string html="<!doctype html><meta name=viewport content='width=device-width,initial-scale=1,viewport-fit=cover'><meta name=referrer content=no-referrer><title>"+title+" · First Draft</title><style>:root{color-scheme:dark}*{box-sizing:border-box}body{margin:0;background:#0f1011;color:#f4f4f5;font:18px/1.75 system-ui,-apple-system,sans-serif}header{position:sticky;top:0;padding:18px max(22px,env(safe-area-inset-left));background:#0f1011ee;border-bottom:1px solid #292b2e;backdrop-filter:blur(16px)}header span{display:block;color:#b794f6;font-size:11px;font-weight:750;letter-spacing:1.7px}h1{font-size:22px;line-height:1.2;margin:5px 0 0}main{width:min(720px,100%);margin:auto;padding:30px max(24px,env(safe-area-inset-left)) 90px}h2{font-size:13px;line-height:1.3;letter-spacing:1.2px;text-transform:uppercase;color:#c4a7f2;border-bottom:1px solid #343139;padding:22px 0 10px;margin:18px 0 10px}p{margin:0;padding:3px 0;overflow-wrap:anywhere}.gap{height:18px}footer{color:#8c9096;font-size:12px;border-top:1px solid #292b2e;margin-top:40px;padding-top:18px}</style><header><span>First Draft · SHARED LYRICS</span><h1>"+title+"</h1></header><main>"+content+"<footer>Shared directly from a PC on this Wi-Fi. This private link expires automatically.</footer></main>";
        await Response(stream,200,"OK","text/html; charset=utf-8",Encoding.UTF8.GetBytes(html),head,"Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n");
        if(!head&&Interlocked.Increment(ref connections)==1)status?.Invoke("connected");
    }
    async Task SendFile(NetworkStream stream,bool head,string[] headers,bool attachment)
    {
        var info=new FileInfo(file);long start=0,end=info.Length-1;bool partial=false;
        var range=headers.FirstOrDefault(h=>h.StartsWith("Range:",StringComparison.OrdinalIgnoreCase));
        if(range!=null)
        {
            var value=range[(range.IndexOf(':')+1)..].Trim();
            if(!value.StartsWith("bytes=",StringComparison.OrdinalIgnoreCase)||value.Contains(',')){await RangeError(stream,info.Length,head);return;}
            var parts=value[6..].Split('-',2);bool valid=parts.Length==2;
            if(valid&&parts[0].Length==0)
            {
                valid=long.TryParse(parts[1],out var suffix)&&suffix>0;
                if(valid)start=Math.Max(0,info.Length-suffix);
            }
            else
            {
                valid=valid&&long.TryParse(parts[0],out start)&&start>=0&&start<info.Length;
                if(valid&&parts[1].Length>0)valid=long.TryParse(parts[1],out end)&&end>=start;
                end=Math.Min(end,info.Length-1);
            }
            if(!valid){await RangeError(stream,info.Length,head);return;}partial=true;
        }
        long length=end-start+1;string encoded=Uri.EscapeDataString(Path.GetFileName(Uri.UnescapeDataString(filePath)));
        string extra=$"Accept-Ranges: bytes\r\nContent-Disposition: {(attachment?"attachment":"inline")}; filename*=UTF-8''{encoded}\r\nCache-Control: no-store\r\n"+(partial?$"Content-Range: bytes {start}-{end}/{info.Length}\r\n":"");
        await WriteHeaders(stream,partial?206:200,partial?"Partial Content":"OK","audio/mpeg",length,extra);if(head)return;
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);input.Position=start;
        var buffer=new byte[65536];long remaining=length;
        while(remaining>0){int n=await input.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,remaining)),cancel.Token);if(n==0)break;await stream.WriteAsync(buffer.AsMemory(0,n),cancel.Token);remaining-=n;}
        if(remaining!=0)return;
        bool complete=start==0&&end==info.Length-1;
        if(attachment&&complete&&Interlocked.Increment(ref downloads)==1)status?.Invoke("downloaded");
        else if(Volatile.Read(ref downloads)==0&&Interlocked.Increment(ref connections)==1)status?.Invoke("connected");
    }
    static Task RangeError(NetworkStream stream,long size,bool head)=>Response(stream,416,"Range Not Satisfiable","text/plain; charset=utf-8",Encoding.UTF8.GetBytes("The requested media range is not available."),head,$"Content-Range: bytes */{size}\r\nCache-Control: no-store\r\n");
    static Task Error(NetworkStream stream,int code,string message)=>Response(stream,code,code==404?"Not Found":"Error","text/plain; charset=utf-8",Encoding.UTF8.GetBytes(message),false,"Cache-Control: no-store\r\n");
    static async Task Response(NetworkStream stream,int code,string reason,string type,byte[] data,bool head,string extra){await WriteHeaders(stream,code,reason,type,data.Length,extra);if(!head)await stream.WriteAsync(data);}
    static async Task WriteHeaders(NetworkStream stream,int code,string reason,string type,long length,string extra)
    {var bytes=Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {reason}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n{extra}\r\n");await stream.WriteAsync(bytes);}
    void Stop(string reason){if(Interlocked.Exchange(ref disposed,1)!=0)return;cancel.Cancel();listener.Stop();if(document==null)try{File.Delete(file);}catch{}status?.Invoke(reason);}
    public void Dispose(){Stop("stopped");}
}
