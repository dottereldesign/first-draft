package design.dotterel.firstdraft.pocket;

import android.content.Context;
import org.json.*;
import java.io.*;
import java.nio.*;
import java.nio.file.Files;
import java.util.*;

final class PerformanceTest {
    static void check(Context context)throws Exception{
        truncatedOffer();
        File temp=Files.createTempDirectory(context.getCacheDir().toPath(),"passes").toFile();
        try{
            RecordingJournal journal=new RecordingJournal(temp);
            String id=UUID.randomUUID().toString();
            byte[] pcm=new byte[96000*7+9600];
            new Random(7).nextBytes(pcm);
            // Simulate Android killing the process before the header flush.
            try(FileOutputStream out=new FileOutputStream(journal.wav(id))){
                out.write(new byte[44]);out.write(pcm);
            }
            JSONObject data=new JSONObject().put("id",id).put("start",1.5).put("loopFrom",48000)
                .put("loopTo",144000).put("words","Test label").put("targetId","fixture").put("created",1000L);
            RecordingJournal.save(journal.journal(id),data);
            journal=new RecordingJournal(temp);
            RecordingJournal.Result result=journal.publish(journal.entries(true)[0]);
            if(!result.continuous||result.count!=4||journal.entries(false).length!=1||journal.entries(true).length!=0)
                throw new AssertionError("Interrupted pass recovery");
            TreeMap<Integer,File> sorted=new TreeMap<>();
            for(File detail:journal.queue.listFiles((d,n)->n.endsWith(".json"))){
                JSONObject metadata=PocketLibrary.read(detail);
                if(!metadata.getString("words").equals("Test label"))throw new AssertionError("Lost captured text");
                int pass=metadata.getInt("pass");
                if(metadata.getDouble("start")!=(pass==1?1.5:1.0))throw new AssertionError("Changed pass placement");
                sorted.put(pass,new File(journal.queue,metadata.getString("id")+".wav"));
            }
            ByteArrayOutputStream joined=new ByteArrayOutputStream();
            for(File file:sorted.values()){
                byte[] bytes=Files.readAllBytes(file.toPath());joined.write(bytes,44,bytes.length-44);
            }
            if(!Arrays.equals(pcm,joined.toByteArray()))throw new AssertionError("Lost samples");
            RecordingJournal.save(journal.journal(id),data);
            journal.publish(journal.journal(id));
            if(journal.queue.list().length!=8)throw new AssertionError("Duplicate passes on retry");
            String oldId=UUID.randomUUID().toString();
            File old=new File(journal.queue,oldId+".wav");
            try(RandomAccessFile legacy=new RandomAccessFile(old,"rw")){legacy.setLength(44+601L*96000);}
            RecordingJournal.save(new File(journal.queue,oldId+".json"),new JSONObject().put("id",oldId).put("start",2));
            journal.adopt(journal.oversized()[0]);
            RecordingJournal reopenedJournal=new RecordingJournal(temp);
            RecordingJournal.Result recovered=reopenedJournal.publish(reopenedJournal.journal(oldId));
            if(old.exists()||recovered.count!=2||recovered.start!=482||reopenedJournal.wav(oldId).length()!=44+601L*96000)
                throw new AssertionError("Previous long take was not recovered intact");
            LocalAudio audio=LocalAudio.read(journal.wav(id));
            if(audio.frames!=pcm.length/2)throw new AssertionError("Header repair");
            VoiceClips clips=new VoiceClips(temp);
            JSONObject row=new JSONObject().put("id","test").put("name","Voice");
            JSONObject op=PocketStash.passage("Label",new JSONArray(),"","","","fixture",88);
            clips.prepare(op,audio,row,.55,.5);
            LocalAudio saved=LocalAudio.read(clips.file(op.getString("id")));
            if(saved.frames!=24000||Math.abs(saved.sample(0,0)-audio.sample(26400,0))>.0001)
                throw new AssertionError("Voice excerpt is misaligned");
            String endpoint="http://localhost/test-"+id+"/";
            PocketLibrary db=new PocketLibrary(context,endpoint);
            try{
                String song=db.importBeat(journal.wav(id),"Test import");
                PocketLibrary reopened=new PocketLibrary(context,endpoint);
                if(!reopened.ready(song)||!song.equals(reopened.last())||reopened.count()!=1)throw new AssertionError("Import persistence");
                JSONObject page=reopened.view(song);
                if(LocalAudio.read(reopened.blob(page.getString("instrumentalSha256"))).frames!=audio.frames)
                    throw new AssertionError("Offline loop length changed");
            }finally{db.db.edit().clear().commit();removeTestFolder(db.folder);}
        }finally{removeTestFolder(temp);}
    }
    private static void truncatedOffer()throws Exception{
        // Return the final byte on the second try, like a reconnect after
        // a Wi-Fi handoff. Bind to the local test device only.
        try(java.net.ServerSocket server=new java.net.ServerSocket(0,2,java.net.InetAddress.getLoopbackAddress())){
            server.setSoTimeout(5000);
            java.util.concurrent.FutureTask<Void> responses=new java.util.concurrent.FutureTask<>(()->{
                for(int i=0;i<2;i++)try(java.net.Socket client=server.accept()){
                    client.setSoTimeout(3000);
                    BufferedReader in=new BufferedReader(new InputStreamReader(client.getInputStream()));
                    for(String line;(line=in.readLine())!=null&&!line.isEmpty();){}
                    String body=i==0?"{":"{}";
                    client.getOutputStream().write(("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n"+body)
                        .getBytes(java.nio.charset.StandardCharsets.US_ASCII));
                }
                return null;
            });
            new Thread(responses,"OfferFixture").start();
            java.net.URL endpoint=new java.net.URL("http",server.getInetAddress().getHostAddress(),server.getLocalPort(),"/offer");
            if(!SessionClient.readOffer(endpoint).equals("{}"))throw new AssertionError("Incomplete pairing response");
            responses.get(5,java.util.concurrent.TimeUnit.SECONDS);
        }
    }
    private static void removeTestFolder(File path){
        File[] files=path.listFiles();
        if(files!=null)for(File child:files)removeTestFolder(child);
        path.delete();
    }
}
