package design.dotterel.firstdraft.pocket;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.RandomAccessFile;
import java.net.HttpURLConnection;
import java.net.URI;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.List;

import javax.crypto.Mac;
import javax.crypto.SecretKeyFactory;
import javax.crypto.spec.PBEKeySpec;
import javax.crypto.spec.SecretKeySpec;

import android.util.Base64;

final class SessionClient {
    interface Progress { void update(long done, long total); }

    static final class HttpFailure extends Exception {
        final int status, retryAfterSeconds;
        HttpFailure(int status, int retryAfterSeconds, String message) { super(message); this.status=status; this.retryAfterSeconds=retryAfterSeconds; }
    }

    static final class Transport {
        final long revision; final double position; final boolean playing;final String instanceId,targetId;
        Transport(JSONObject json) { targetId=json.optString("targetId");instanceId=json.optString("instanceId","");revision=json.optLong("revision",0);position=json.optDouble("position",0);playing=json.optBoolean("playing",false); }
    }


    static final class Manifest {
        volatile String baseUrl, fallbackUrl;
        final String kind, mixId, targetId, title, lyrics, audioUrl, sha256, coverUrl, coverSha256, appUrl, appSha256, appVersionName, appReleaseNotes;
        final double duration, bpm;final boolean deferredMix;
        final long bytes, coverBytes, appBytes;
        final int chunkBytes, appVersionCode;
        final List<Asset> assets=new ArrayList<>();

        Manifest(String baseUrl, String fallbackUrl, JSONObject json) {
            this.baseUrl=baseUrl;this.fallbackUrl=fallbackUrl;
            deferredMix=json.optBoolean("deferredMix");mixId=json.optString("mixId");kind=json.optString("sessionKind","record");targetId=json.optString("targetId","");title=json.optString("title","First Draft");lyrics=json.optString("lyrics","");
            audioUrl=json.optString("instrumentalUrl","api/instrumental");sha256=json.optString("instrumentalSha256","");duration=json.optDouble("duration",0);bpm=json.optDouble("bpm",0);bytes=json.optLong("instrumentalBytes",0);
            coverUrl=json.optString("coverUrl","");coverSha256=json.optString("coverSha256","");coverBytes=json.optLong("coverBytes",0);
            JSONArray list=json.optJSONArray("assets");if(list!=null)for(int i=0;i<list.length();i++)assets.add(new Asset(list.optJSONObject(i)));
            chunkBytes=Math.min(512*1024,Math.max(64*1024,json.optInt("takeChunkBytes",512*1024)));
            appUrl=json.optString("pocketAppUrl","");appSha256=json.optString("pocketAppSha256","");appBytes=json.optLong("pocketAppBytes",0);appVersionCode=json.optInt("pocketAppVersionCode",0);appVersionName=json.optString("pocketAppVersionName","");appReleaseNotes=json.optString("pocketAppReleaseNotes","");
        }
    }

    static final class Asset {
        final String id,kind,label,url,sha256,group;final long bytes;final double start,sourceOffset,duration,gain;final boolean enabled;File file;
        Asset(JSONObject json){id=json.optString("id","");kind=json.optString("kind","");label=json.optString("label",id);url=json.optString("url","");sha256=json.optString("sha256","");group=json.optString("group","");bytes=json.optLong("bytes",0);start=json.optDouble("start",0);sourceOffset=json.optDouble("sourceOffset",0);duration=json.optDouble("duration",0);gain=json.optDouble("gain",1);enabled=json.optBoolean("enabled",true);}
    }

    static String normalize(String raw) throws Exception {
        String value=raw==null?"":raw.trim();URI uri=URI.create(value);
        boolean secure="https".equalsIgnoreCase(uri.getScheme())&&uri.getHost()!=null,local=privateHttp(value);
        if(!secure&&!local)throw new Exception("Scan a current First Draft Pocket QR code.");
        return slash(value);
    }



    static Manifest fetchUpdate(String raw)throws Exception{
        String base=normalize(raw);
        return new Manifest(base,"",new JSONObject(readOffer(new URL(base+"api/app-update"))));
    }
    // Never carry another PC's saved address over to a new pairing.
    static boolean samePair(String base,String candidate){
        try{
            URI a=URI.create(base),b=URI.create(candidate);
            return privateHttp(candidate)&&a.getRawPath().equals(b.getRawPath())&&
                (!privateHttp(base)||a.getPort()==b.getPort())&&
                b.getRawQuery()==null&&b.getRawFragment()==null&&b.getRawUserInfo()==null;
        }catch(Exception ignored){return false;}
    }

    static Manifest fetchManifest(String raw,String remembered)throws Exception{
        String base=normalize(raw);
        String alternate=samePair(base,remembered)?remembered:"";
        if(!alternate.isEmpty()&&!reachable(base)&&reachable(alternate)){
            String temp=base;base=alternate;alternate=temp;
        }
        JSONObject json=new JSONObject(readOffer(new URL(base+"api/manifest?quick=1")));
        int protocol=json.optInt("protocol",0);
        if(protocol<1||protocol>2)throw new Exception("This desktop build uses an incompatible phone protocol.");
        Manifest result=new Manifest(base,alternate,json);
        learnRoutes(result,base,json.optJSONArray("localUrls"));
        return result;
    }

    // A truncated offer is a safe read to repeat. Never replay a write here.
    static String readOffer(URL url)throws Exception{
        for(int attempt=0;;attempt++){
            try{return request("GET",url,null,null);}
            catch(java.net.ProtocolException|java.io.EOFException interrupted){
                if(attempt>=2)throw interrupted;
                Thread.sleep(100L<<attempt);
            }
        }
    }

    private static boolean reachable(String base){
        try{return ping(base);}catch(Exception ignored){return false;}
    }

    private static void learnRoutes(Manifest session,String contacted,JSONArray local){
        if(local==null)return;
        String preferred=null,other=null;
        for(int i=0;i<local.length();i++){
            String candidate=local.optString(i,"");
            if(!samePair(contacted,candidate))continue;
            if(!candidate.equals(contacted)&&!reachable(candidate))continue;
            if(preferred==null)preferred=candidate;
            else if(!preferred.equals(candidate)){other=candidate;break;}
        }
        if(preferred==null)return;
        synchronized(session){
            if(!session.baseUrl.equals(contacted))return;
            if(!preferred.equals(contacted)){
                session.fallbackUrl=contacted;
                session.baseUrl=preferred;
            }else if(other!=null&&session.fallbackUrl.isEmpty())session.fallbackUrl=other;
        }
    }

    static void refreshRoutes(Manifest session)throws Exception{
        String base=session.baseUrl;
        JSONObject info=new JSONObject(request("GET",new URL(base+"api/ping"),null,null,1200,1800));
        learnRoutes(session,base,info.optJSONArray("localUrls"));
    }

    static File downloadInstrumental(Manifest manifest,File destination,Progress progress)throws Exception{return download(manifest,manifest.audioUrl,destination,manifest.bytes,manifest.sha256,true,progress);}
    static File downloadAsset(Manifest manifest,Asset asset,File destination,Progress progress)throws Exception{return download(manifest,asset.url,destination,asset.bytes,asset.sha256,true,progress);}
    static File downloadCover(Manifest manifest,File destination,Progress progress)throws Exception{return download(manifest,manifest.coverUrl,destination,manifest.coverBytes,manifest.coverSha256,true,progress);}
    static File downloadApp(Manifest manifest,File destination,Progress progress)throws Exception{
        if(manifest.appUrl.isBlank()||manifest.appBytes<=0||manifest.appSha256.isBlank())throw new Exception("This desktop build does not include a First Draft Pocket update.");
        return download(manifest,manifest.appUrl,destination,manifest.appBytes,manifest.appSha256,false,progress);
    }

    private static File download(Manifest manifest,String path,File destination,long bytes,String hash,boolean resume,Progress progress)throws Exception{
        try{return downloadVerified(new URL(manifest.baseUrl+path),destination,bytes,hash,resume,progress);}
        catch(Exception first){if(manifest.fallbackUrl.isBlank()||!retryable(first))throw first;return downloadVerified(new URL(manifest.fallbackUrl+path),destination,bytes,hash,resume,progress);}
    }

    private static File downloadVerified(URL url,File destination,long expectedBytes,String expectedSha256,boolean resumeAllowed,Progress progress)throws Exception{
        File partial=new File(destination.getPath()+".partial");long existing=resumeAllowed&&partial.isFile()?partial.length():0;
        if(expectedBytes>0&&existing>=expectedBytes){if(!partial.delete())throw new Exception("Could not reset an incomplete download.");existing=0;}
        // Start with the normal streaming path. On a truncated or corrupt
        // response retry in bounded ranges, verifying the complete file again.
        for(int attempt=0;attempt<2;attempt++){
            long start=attempt==0?existing:0;
            int retries=0;
            try{
                do{
                    long offset=start,end=attempt==0?expectedBytes-1:Math.min(start+32767,expectedBytes-1);
                    HttpURLConnection connection=open(url,"GET");
                    try{
                        if(attempt>0||start>0)connection.setRequestProperty("Range","bytes="+start+"-"+(attempt>0?Long.toString(end):""));
                        int status=connection.getResponseCode();
                        if(status!=200&&status!=206)throw httpError(connection,status);
                        if(status==200)start=0;
                        if(status==206&&!("bytes "+start+"-"+end+"/"+expectedBytes).equals(connection.getHeaderField("Content-Range")))
                            throw new java.io.IOException("Unexpected download range.");
                        try(InputStream input=new BufferedInputStream(connection.getInputStream());OutputStream output=new FileOutputStream(partial,start>0)){
                            byte[] buffer=new byte[64*1024];int read;
                            while((read=input.read(buffer))>=0){output.write(buffer,0,read);start+=read;progress.update(start,expectedBytes);}
                        }
                        if(expectedBytes>0&&start!=(status==206?end+1:expectedBytes))throw new java.io.IOException("The private download was incomplete.");
                        retries=0;
                    }catch(java.io.IOException interrupted){
                        // A dropped connection near the end of a big beat
                        // should cost one range request, not the whole file.
                        // Only reuse bytes when the final hash is known.
                        if(attempt==0&&resumeAllowed&&!expectedSha256.isEmpty()&&start>offset&&
                            start<expectedBytes&&partial.length()==start&&retries++<2)continue;
                        if(attempt==0||retries++>=2)throw interrupted;
                        try(RandomAccessFile file=new RandomAccessFile(partial,"rw")){file.setLength(offset);}
                        start=offset;
                    }finally{connection.disconnect();}
                }while(start<expectedBytes);
                if(!expectedSha256.isEmpty()&&!expectedSha256.equalsIgnoreCase(sha256(partial))){
                    partial.delete();throw new java.io.IOException("The private download failed its integrity check. Connect again to download a fresh copy.");
                }
                break;
            }catch(java.io.IOException failure){
                if(attempt>0||expectedBytes<=0)throw failure;
            }
        }
        if(destination.exists()&&!destination.delete())throw new Exception("Could not replace the previous download.");if(!partial.renameTo(destination))throw new Exception("Could not finish the private download.");return destination;
    }

    static JSONObject library(Manifest source,JSONObject body)throws Exception{
        JSONObject result=new JSONObject(request(source,"POST","api/studio",body.toString().getBytes(StandardCharsets.UTF_8),"application/json"));
        if(result.has("error"))throw new java.io.IOException(result.getString("error"));
        return result;
    }
    static JSONObject stash(Manifest source,JSONObject body)throws Exception{
        JSONObject result=new JSONObject(request(source,"POST","api/stash",body.toString().getBytes(StandardCharsets.UTF_8),"application/json"));
        if(result.has("error"))throw new java.io.IOException(result.getString("error"));
        return result;
    }
    static final class UploadPaused extends java.io.IOException {}
    static JSONObject uploadTake(Manifest manifest,JSONObject saved,File wav,java.util.function.BooleanSupplier paused,Progress progress)throws Exception{
        String beatHash=saved.optString("beatHash");
        JSONObject begin=new JSONObject().put("targetId",manifest.targetId).put("uploadId",saved.getString("id"))
            .put("size",wav.length()).put("resume",true);
        for(String key:new String[]{"writingId","start","timingReliable","performer","recordingMode","hardwareAec","loopTake","pass","part","performance","words"})
            if(saved.has(key))begin.put(key,saved.get(key));
        if(!beatHash.isEmpty())begin.put("beatHash",beatHash).put("audioHash",sha256(wav));
        return upload(manifest,begin,wav,paused,progress);
    }
    static JSONObject uploadBeat(Manifest link,JSONObject page,File file,java.util.function.BooleanSupplier paused)throws Exception{
        String id=page.getString("targetId"),hash=page.getString("instrumentalSha256");
        JSONObject begin=new JSONObject().put("targetId",id).put("uploadId","beat-"+id)
            .put("instrumental",true).put("title",page.getString("title")).put("size",file.length())
            .put("beatHash",hash).put("audioHash",hash).put("resume",true);
        return upload(link,begin,file,paused,(n,total)->{});
    }
    private static JSONObject upload(Manifest manifest,JSONObject begin,File wav,java.util.function.BooleanSupplier paused,Progress progress)throws Exception{
        String id=begin.getString("uploadId");
        if(paused.getAsBoolean())throw new UploadPaused();
        JSONObject state=new JSONObject(request(manifest,"POST","api/takes/begin",begin.toString().getBytes(StandardCharsets.UTF_8),"application/json"));
        if(state.optBoolean("completed"))return finish(manifest,id);
        long offset=Math.max(0,Math.min(wav.length(),state.optLong("offset",0)));int chunk=Math.min(512*1024,Math.max(64*1024,state.optInt("chunkLimit",512*1024)));
        try(RandomAccessFile input=new RandomAccessFile(wav,"r")){byte[] bytes=new byte[chunk];while(offset<wav.length()){
            if(paused.getAsBoolean())throw new UploadPaused();
            input.seek(offset);int count=input.read(bytes,0,(int)Math.min(bytes.length,wav.length()-offset));if(count<=0)throw new Exception("The saved phone take could not be read.");
            JSONObject reply=chunk(manifest,id,offset,bytes,count);long acknowledged=reply.optLong("offset",-1);if(acknowledged<=offset||acknowledged>wav.length())throw new Exception("The desktop returned an invalid upload checkpoint.");offset=acknowledged;progress.update(offset,wav.length());
        }}return finish(manifest,id);
    }

    static JSONObject editTake(Manifest source,String action,String id,String revision,String name,int position)throws Exception{
        JSONObject body=new JSONObject().put("targetId",source.targetId).put("action",action)
            .put("takeId",id).put("takeRevision",revision).put("name",name).put("position",position);
        JSONObject result=new JSONObject(request(source,"POST","api/studio",body.toString().getBytes(StandardCharsets.UTF_8),"application/json"));
        if(result.has("error"))throw new Exception(result.getString("error"));
        if(!result.optBoolean("ok")||!result.has("takes"))throw new Exception("Check that Windows Studio is up to date and on this song.");
        return result;
    }

    static JSONObject studioAction(Manifest manifest,String action,String songId)throws Exception{
        JSONObject body=new JSONObject().put("targetId",manifest.targetId).put("action",action).put("songId",songId);
        JSONObject result=new JSONObject(request(manifest,"POST","api/studio",body.toString().getBytes(StandardCharsets.UTF_8),"application/json"));
        if(result.has("error"))throw new Exception(result.getString("error"));
        if(result.has("targetId"))throw new Exception("Song changed. Try again.");
        return result;
    }
    static JSONObject studio(Manifest manifest,String revision,String takeRevision)throws Exception{
        byte[] body=new JSONObject().put("targetId",manifest.targetId).put("revision",revision).put("takeRevision",takeRevision).toString().getBytes(StandardCharsets.UTF_8);
        return new JSONObject(request(manifest,"POST","api/studio",body,"application/json"));
    }
    static List<Asset> fetchSharedTakes(Manifest manifest,String takeId)throws Exception{
        JSONObject state=new JSONObject(request(manifest,"POST","api/mix",new JSONObject().put("takeId",takeId).put("targetId",manifest.targetId).toString().getBytes(StandardCharsets.UTF_8),"application/json"));JSONArray list=state.optJSONArray("assets");List<Asset> result=new ArrayList<>();if(list!=null)for(int i=0;i<list.length();i++)result.add(new Asset(list.getJSONObject(i)));return result;
    }

    static File downloadReview(Manifest manifest,String path,File destination)throws Exception{
        if(path==null||path.isBlank())throw new Exception("The cleaned take is not available.");
        Exception first=null;for(String base:endpoints(manifest))try{
            HttpURLConnection connection=open(new URL(base+path),"GET");int status=connection.getResponseCode();if(status<200||status>=300)throw httpError(connection,status);
            File partial=new File(destination.getPath()+".partial");try(InputStream input=new BufferedInputStream(connection.getInputStream());OutputStream output=new FileOutputStream(partial,false)){byte[] bytes=new byte[64*1024];int read;while((read=input.read(bytes))>=0)output.write(bytes,0,read);}finally{connection.disconnect();}
            if(destination.exists()&&!destination.delete())throw new Exception("Could not replace the previous clean review.");if(!partial.renameTo(destination))throw new Exception("Could not finish the clean review.");return destination;
        }catch(Exception error){if(first==null)first=error;if(!retryable(error))throw error;}throw first==null?new Exception("The clean review could not reach the phone."):first;
    }

    static Transport sendControl(Manifest manifest,String action,double position,boolean play,long revision,String clientId,String performer)throws Exception{
        JSONObject body=new JSONObject().put("targetId",manifest.targetId).put("action",action).put("mode","phone").put("position",position).put("play",play).put("revision",revision).put("clientId",clientId).put("performer",performer);return new Transport(new JSONObject(controlRequest(manifest,"POST","api/control",body.toString().getBytes(StandardCharsets.UTF_8),"application/json")));
    }

    static Transport fetchTransport(Manifest manifest)throws Exception{return new Transport(new JSONObject(controlRequest(manifest,"GET","api/transport",null,null)));}


    private static JSONObject chunk(Manifest manifest,String id,long offset,byte[] bytes,int count)throws Exception{
        Exception first=null;for(String base:endpoints(manifest))try{
            HttpURLConnection connection=open(new URL(base+"api/takes/"+id+"/chunk?offset="+offset),"PUT");connection.setRequestProperty("Content-Type","application/octet-stream");connection.setFixedLengthStreamingMode(count);connection.setDoOutput(true);
            try(OutputStream output=connection.getOutputStream()){output.write(bytes,0,count);}int status=connection.getResponseCode();if(status<200||status>=300)throw httpError(connection,status);
            try{return new JSONObject(read(connection.getInputStream()));}finally{connection.disconnect();}
        }catch(Exception error){if(first==null)first=error;if(!retryable(error))throw error;}throw first==null?new Exception("The phone could not reach the desktop."):first;
    }

    private static JSONObject finish(Manifest manifest,String id)throws Exception{return new JSONObject(request(manifest,"POST","api/takes/"+id+"/finish","{}".getBytes(StandardCharsets.UTF_8),"application/json"));}
    private static String request(Manifest manifest,String method,String path,byte[] body,String type)throws Exception{
        Exception first=null;for(String base:endpoints(manifest))try{return request(method,new URL(base+path),body,type);}catch(Exception error){if(first==null)first=error;if(!retryable(error))throw error;}throw first==null?new Exception("The phone could not reach the desktop."):first;
    }
    private static String controlRequest(Manifest manifest,String method,String path,byte[] body,String type)throws Exception{
        Exception first=null;for(String base:endpoints(manifest))try{
            String reply=request(method,new URL(base+path),body,type,1200,2500);
            synchronized(manifest){
                if(base.equals(manifest.fallbackUrl)){
                    manifest.fallbackUrl=manifest.baseUrl;
                    manifest.baseUrl=base;
                }
            }
            return reply;
        }catch(Exception error){if(first==null)first=error;if(!retryable(error))throw error;}throw first==null?new Exception("The phone could not reach the desktop controls."):first;
    }

    private static String[] endpoints(Manifest manifest){
        synchronized(manifest){
            return manifest.fallbackUrl.isBlank()?new String[]{manifest.baseUrl}:new String[]{manifest.baseUrl,manifest.fallbackUrl};
        }
    }
    static int retryAfterSeconds(Exception error){return error instanceof HttpFailure?Math.max(0,((HttpFailure)error).retryAfterSeconds):0;}
    private static boolean retryable(Exception error){return !(error instanceof HttpFailure)||((HttpFailure)error).status>=500||((HttpFailure)error).status==408||((HttpFailure)error).status==429;}

    private static String request(String method,URL url,byte[] body,String type)throws Exception{
        return request(method,url,body,type,8_000,45_000);
    }
    private static String request(String method,URL url,byte[] body,String type,int connectTimeout,int readTimeout)throws Exception{
        HttpURLConnection connection=open(url,method);connection.setConnectTimeout(connectTimeout);connection.setReadTimeout(readTimeout);if(body!=null){connection.setDoOutput(true);connection.setFixedLengthStreamingMode(body.length);if(type!=null)connection.setRequestProperty("Content-Type",type);try(OutputStream output=connection.getOutputStream()){output.write(body);}}
        int status=connection.getResponseCode();if(status<200||status>=300)throw httpError(connection,status);try{return read(connection.getInputStream());}finally{connection.disconnect();}
    }

    private static boolean ping(String base)throws Exception{HttpURLConnection connection=(HttpURLConnection)new URL(slash(base)+"api/ping").openConnection();connection.setConnectTimeout(900);connection.setReadTimeout(900);connection.setRequestProperty("Cache-Control","no-store");try{return connection.getResponseCode()==200;}finally{connection.disconnect();}}
    private static HttpURLConnection open(URL url,String method)throws Exception{HttpURLConnection connection=(HttpURLConnection)url.openConnection();connection.setRequestMethod(method);connection.setConnectTimeout(8_000);connection.setReadTimeout(45_000);connection.setRequestProperty("Accept","application/json");connection.setRequestProperty("Cache-Control","no-store");return connection;}

    private static Exception httpError(HttpURLConnection connection,int status){
        if(status==405){
            connection.disconnect();
            return new HttpFailure(status,0,"Update and restart First Draft on Windows, then open Studio.");
        }
        try{String retry=connection.getHeaderField("Retry-After");int seconds=0;try{seconds=Integer.parseInt(retry);}catch(Exception ignored){}InputStream stream=connection.getErrorStream();String body=stream==null?"":read(stream);String message;
            if(status>=500)message="Connection relay temporarily unavailable (HTTP "+status+").";else{try{JSONObject problem=new JSONObject(body);body=problem.optString("error",problem.optString("message",body));}catch(Exception ignored){}message=body.replaceAll("<[^>]+>"," ").replaceAll("\\s+"," ").trim();if(message.isBlank())message="Phone session request failed (HTTP "+status+").";if(message.length()>240)message=message.substring(0,240)+"…";}return new HttpFailure(status,seconds,message);
        }catch(Exception ignored){return new HttpFailure(status,0,"Phone session request failed (HTTP "+status+").");}finally{connection.disconnect();}
    }

    private static boolean privateHttp(String value){
        try{URL url=new URL(value);if(!"http".equalsIgnoreCase(url.getProtocol()))return false;String[] parts=url.getHost().split("\\.");if(parts.length!=4)return false;int a=Integer.parseInt(parts[0]),b=Integer.parseInt(parts[1]);return a==10||a==192&&b==168||a==172&&b>=16&&b<=31;}catch(Exception ignored){return false;}
    }
    private static String slash(String value){return value.endsWith("/")?value:value+"/";}
    private static String read(InputStream input)throws Exception{try(input;ByteArrayOutputStream output=new ByteArrayOutputStream()){byte[] buffer=new byte[8192];int count;while((count=input.read(buffer))>=0)output.write(buffer,0,count);return new String(output.toByteArray(),StandardCharsets.UTF_8);}}
    static String sha256(File file)throws Exception{MessageDigest digest=MessageDigest.getInstance("SHA-256");try(InputStream input=new FileInputStream(file)){byte[] buffer=new byte[64*1024];int count;while((count=input.read(buffer))>=0)digest.update(buffer,0,count);}StringBuilder value=new StringBuilder();for(byte b:digest.digest())value.append(String.format("%02x",b));return value.toString();}
}
