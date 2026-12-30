package design.dotterel.firstdraft.pocket;

import org.json.JSONObject;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.*;

/** A single continuous recording is durable before any upload is visible.
 * Replaying an interrupted split regenerates the same take IDs. */
final class RecordingJournal {
    final File directory,queue;
    RecordingJournal(File files){
        directory=new File(files,"recordings");
        queue=new File(files,"takes");
        directory.mkdirs();queue.mkdirs();
    }
    File wav(String id){return new File(directory,UUID.fromString(id)+".wav");}
    File journal(String id){return new File(directory,UUID.fromString(id)+".recording");}

    // Older builds left recordings longer than the desktop transfer limit
    // in the queue forever. Claim the metadata first. If Android stops us
    // between renames, publish() can still find the original in either place.
    private static final long OLD_LIMIT=44+600*PassPlan.RATE*2;
    File[] oversized(){
        File[] files=queue.listFiles(f->f.getName().endsWith(".wav")&&f.length()>OLD_LIMIT&&
            new File(queue,f.getName().replace(".wav",".json")).isFile());
        return files==null?new File[0]:files;
    }
    void adopt(File audio)throws Exception{
        String id=UUID.fromString(audio.getName().replace(".wav","")).toString();
        File detail=new File(queue,id+".json");
        if(!audio.equals(new File(queue,id+".wav"))||audio.length()<=OLD_LIMIT||
            !id.equals(PocketLibrary.read(detail).getString("id"))||journal(id).exists()||wav(id).exists())
            throw new IOException("Could not reopen this saved take.");
        android.system.Os.rename(detail.getPath(),journal(id).getPath());
    }

    static void save(File file,JSONObject data)throws Exception{
        File temp=new File(file.getPath()+".tmp");
        try(FileOutputStream out=new FileOutputStream(temp)){
            out.write(data.toString().getBytes(StandardCharsets.UTF_8));
            out.getFD().sync();
        }
        android.system.Os.rename(temp.getPath(),file.getPath());
    }
    static final class Result {
        File last;
        double start;
        int count;
        boolean continuous;
    }
    static void setTiming(JSONObject info,LoopClock clock,long frames)throws Exception{
        long from=info.optLong("loopFrom"),to=info.optLong("loopTo");
        if(to<=from||to-from<PassPlan.MIN)return;
        long start=Math.round(info.optDouble("start",0)*PassPlan.RATE);
        if(start>=to)start=from+(start-from)%(to-from);
        org.json.JSONArray cuts=new org.json.JSONArray();
        long last=0;
        for(long at=to-start;last<frames;at+=to-from){
            long boundary=clock.boundary(at);
            if(boundary<=last)return; // fall back to nominal spacing
            last=Math.min(frames,boundary);
            cuts.put(last);
        }
        info.put("cuts",cuts);
    }
    private static void cut(RandomAccessFile source,File dest,PassPlan.Part part)throws Exception{
        File temp=new File(dest.getPath()+".tmp");
        try{
            source.seek(44+2*part.offset);
            try(FileOutputStream out=new FileOutputStream(temp)){
                out.write(new byte[44]);
                byte[] buffer=new byte[128*1024];
                for(long left=part.frames*2;left>0;){
                    int n=(int)Math.min(left,buffer.length);
                    source.readFully(buffer,0,n);out.write(buffer,0,n);left-=n;
                }
                out.getFD().sync();
            }
            AudioCapture.repairWav(temp);
            android.system.Os.rename(temp.getPath(),dest.getPath());
        }finally{temp.delete();}
    }
    Result publish(File meta)throws Exception{
        JSONObject info=PocketLibrary.read(meta);
        String id=info.getString("id");
        File source=wav(id);
        if(!source.exists()){
            File previous=new File(queue,UUID.fromString(id)+".wav");
            if(previous.length()>OLD_LIMIT)android.system.Os.rename(previous.getPath(),source.getPath());
        }
        if(!source.isFile())throw new IOException("Missing the original recording.");
        if(source.length()<=44){
            meta.delete();source.delete();return new Result();
        }
        AudioCapture.repairWav(source);
        long frames=(source.length()-44)/2,from=info.optLong("loopFrom"),to=info.optLong("loopTo");
        org.json.JSONArray measured=info.optJSONArray("cuts");
        long[] cuts=new long[measured==null?0:measured.length()];
        for(int i=0;i<cuts.length;i++)cuts[i]=measured.getLong(i);
        info.remove("cuts");
        List<PassPlan.Part> parts=PassPlan.split(frames,Math.round(info.optDouble("start",0)*PassPlan.RATE),from,to,cuts);
        Result result=new Result();
        result.continuous=to>from||parts.size()>1||frames<PassPlan.MIN;
        try(RandomAccessFile input=new RandomAccessFile(source,"r")){
            for(PassPlan.Part part:parts){
                // Sub-50 ms edge fragments stay in the full original. They
                // cannot stand alone as a playable project take.
                if(part.frames<PassPlan.MIN)continue;
                String child=parts.size()==1?id:UUID.nameUUIDFromBytes((id+"/"+part.offset).getBytes(StandardCharsets.UTF_8)).toString();
                File audio=new File(queue,child+".wav");
                File detail=new File(queue,child+".json");
                double at=part.start/(double)PassPlan.RATE;
                JSONObject row=new JSONObject(info.toString()).put("id",child).put("start",at);
                if(result.continuous){
                    row.put("performance",id).put("pass",part.pass).put("part",part.number)
                        .put("loopTake",to>from).put("created",info.optLong("created")+part.offset/48);
                }
                if(!audio.exists()||audio.length()!=44+part.frames*2){
                    if(parts.size()==1&&!audio.exists()){
                        try{Files.createLink(audio.toPath(),source.toPath());}
                        catch(IOException|UnsupportedOperationException e){cut(input,audio,part);}
                    }else cut(input,audio,part);
                }
                save(detail,row);
                result.last=audio;result.start=at;result.count++;
            }
        }
        if(result.continuous){
            info.put("duration",frames/(double)PassPlan.RATE).put("takes",result.count);
            save(new File(directory,id+".json"),info);
        }
        if(!meta.delete())throw new IOException("Could not close the recording journal.");
        if(!result.continuous)source.delete();
        return result;
    }
    File[] entries(boolean unfinished){
        File[] files=directory.listFiles((dir,name)->name.endsWith(unfinished?".recording":".json"));
        if(files==null)return new File[0];
        Arrays.sort(files,Comparator.comparingLong(File::lastModified).reversed());
        return files;
    }
    void remove(String id)throws IOException{
        if(journal(id).exists())throw new IOException("Still saving this recording.");
        if(!wav(id).delete()||!new File(directory,id+".json").delete())throw new IOException("Could not remove this recording.");
    }
}
