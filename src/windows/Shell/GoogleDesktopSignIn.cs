using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

static class GoogleDesktopSignIn
{
    public static async Task<string> Run(string nonce,GoogleSignInSettings settings,CancellationToken cancellation)
    {
        string client=settings.Client("windows"),state=GoogleTokenVerifier.Random(),verifier=GoogleTokenVerifier.Random();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromMinutes(3));
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        string redirect=$"http://{listener.LocalEndpoint}/";
        string Query(IEnumerable<KeyValuePair<string,string>> args)=>string.Join("&",args.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));
        var parameters=new Dictionary<string,string>{{"client_id",client},{"redirect_uri",redirect},{"response_type","code"},{"scope","openid email profile"},{"state",state},{"nonce",nonce},{"code_challenge",GoogleTokenVerifier.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))},{"code_challenge_method","S256"},{"prompt","select_account"}};
        Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?"+Query(parameters)){UseShellExecute=true});
        string code="";
        while(code.Length==0)
        {
            using var socket=await listener.AcceptTcpClientAsync(deadline.Token);
            using var stream=socket.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
            using var requestTimeout=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            string request="";
            // Read a bounded request line; never reflect the OAuth code into HTML or logs.
            var buffer=new char[1];while(request.Length<8192){if(await reader.ReadAsync(buffer.AsMemory(),requestTimeout.Token)==0)break;request+=buffer[0];if(buffer[0]=='\n')break;}
            var parts=request.Trim().Split(' ');var query=new Dictionary<string,string>();
            if(parts.Length==3&&parts[0]=="GET"&&parts[1].StartsWith("/?"))
                foreach(string pair in parts[1][2..].Split('&')){var kv=pair.Split('=',2);if(kv.Length==2)query[Uri.UnescapeDataString(kv[0])]=Uri.UnescapeDataString(kv[1].Replace('+',' '));}
            bool valid=query.GetValueOrDefault("state")==state;
            string body=valid?"<!doctype html><title>Return to the app</title><p>You can return to First Draft. It will finish checking your sign-in.</p>":"Invalid sign-in response.";
            byte[] response=Encoding.UTF8.GetBytes("HTTP/1.1 "+(valid?"200 OK":"400 Bad Request")+"\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\n\r\n"+body);
            await stream.WriteAsync(response,deadline.Token);
            if(!valid)continue;
            if(query.ContainsKey("error"))throw new InvalidOperationException("Google sign-in was cancelled. Your local profile is unchanged.");
            code=query.GetValueOrDefault("code")??"";
        }
        listener.Stop();
        using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(20)};
        var form=new Dictionary<string,string>{{"code",code},{"client_id",client},{"redirect_uri",redirect},{"code_verifier",verifier},{"grant_type","authorization_code"}};
        if(settings.DesktopClientSecret.Length>0)form["client_secret"]=settings.DesktopClientSecret;
        using var reply=await http.PostAsync("https://oauth2.googleapis.com/token",new FormUrlEncodedContent(form),deadline.Token);
        if(!reply.IsSuccessStatusCode)throw new InvalidOperationException("Google could not complete sign-in. Check the Desktop OAuth client configuration and try again.");
        using var result=JsonDocument.Parse(await reply.Content.ReadAsStringAsync(deadline.Token));
        return result.RootElement.GetProperty("id_token").GetString()??throw new InvalidOperationException("Google did not return an identity.");
    }
}
