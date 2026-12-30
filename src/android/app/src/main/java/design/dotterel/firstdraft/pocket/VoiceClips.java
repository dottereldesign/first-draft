package design.dotterel.firstdraft.pocket;

import android.util.Base64;
import org.json.*;
import java.io.*;
import java.nio.*;
import java.nio.file.Files;
import java.util.*;
import java.util.function.BooleanSupplier;

// Only references travel in Stash snapshots. Download each tiny vocal once,
// even if the source project is no longer kept offline.
final class VoiceClips {
    private final File folder;
    VoiceClips(File library){folder=new File(library,"voices");folder.mkdirs();}
    File file(String id)throws IOException{
        if(!id.matches("[a-f0-9]{32}"))throw new IOException("Invalid voice clip.");
        return new File(folder,id+".wav");
    }
    static LocalAudio slice(LocalAudio take,double from,double duration)throws IOException{
        if(!Double.isFinite(from+duration)||from<0||duration<.05||duration>20.001)throw new IOException("Choose up to 20 seconds.");
        int n=(int)Math.min(960000,Math.min(Math.round(duration*48000),Math.round((take.frames/(double)take.rate-from)*48000)));
        if(n<2400)throw new IOException("Choose a longer phrase.");
        ByteBuffer pcm=ByteBuffer.allocate(n*2).order(ByteOrder.LITTLE_ENDIAN);
        for(int i=0;i<n;i++){
            double at=(from+i/48000.0)*take.rate;
            int pos=(int)at;double t=at-pos;
            double a=(take.sample(pos,0)+take.sample(pos,1))*.5;
            double b=(take.sample(pos+1,0)+take.sample(pos+1,1))*.5;
            pcm.putShort((short)Math.max(-32768,Math.min(32767,Math.round((a+t*(b-a))*32768))));
        }
        pcm.flip();
        return new LocalAudio(pcm,48000,1,2);
    }
    void prepare(JSONObject op,LocalAudio audio,JSONObject row,double from,double duration)throws Exception{
        String id=op.getString("id");
        LocalAudio clip=slice(audio,from,duration);
        File dest=file(id),temp=File.createTempFile("voice-",".tmp",folder);
        try{
            clip.saveWave(temp);
            android.system.Os.rename(temp.getPath(),dest.getPath());
        }finally{temp.delete();}
        op.put("voice",new JSONObject().put("id",id).put("targetId",op.getString("targetId"))
            .put("audioId",PocketLibrary.key(row)).put("start",from).put("label",row.optString("name","Voice"))
            .put("bpm",op.optDouble("bpm",0)).put("duration",clip.frames/48000.0));
    }
    JSONObject send(SessionClient.Manifest link,JSONObject op,boolean supported)throws Exception{
        if(op.has("voice")){
            if(!supported)return new JSONObject().put("retry",true);
            File clip=file(op.getString("id"));
            if(!clip.isFile()||clip.length()>1920044)throw new IOException("Missing saved clip.");
            op.put("voiceAudio",Base64.encodeToString(Files.readAllBytes(clip.toPath()),Base64.NO_WRAP));
        }
        return SessionClient.stash(link,op);
    }
    private long downloaded=-1;
    void pull(SessionClient.Manifest link,PocketStash stash,BooleanSupplier paused)throws Exception{
        long revision=stash.serial();
        if(downloaded==revision)return;
        JSONArray entries=stash.entries();
        for(int i=0;i<entries.length();i++){
            JSONArray voices=entries.getJSONObject(i).optJSONArray("voices");
            if(voices==null)continue;
            for(int j=0;j<voices.length();j++){
                if(paused.getAsBoolean())throw new SessionClient.UploadPaused();
                String id=voices.getJSONObject(j).getString("id");
                File target=file(id);
                if(target.length()>44)continue;
                JSONObject info=SessionClient.stash(link,new JSONObject().put("action","voice").put("voiceId",id));
                SessionClient.Asset asset=new SessionClient.Asset(info);
                if(asset.bytes<=44||asset.bytes>2_000_000||folder.getUsableSpace()<asset.bytes+16000000)
                    throw new IOException("Can’t save voice clip.");
                SessionClient.downloadAsset(link,asset,target,(n,total)->{if(paused.getAsBoolean())throw new java.util.concurrent.CancellationException();});
            }
        }
        downloaded=revision;
    }
}
