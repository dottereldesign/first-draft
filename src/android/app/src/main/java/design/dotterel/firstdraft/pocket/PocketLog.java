package design.dotterel.firstdraft.pocket;

import android.content.Context;
import android.os.Build;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.FileReader;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayDeque;
import java.util.Date;
import java.util.Locale;

final class PocketLog {
    private static final long MAX_BYTES=512*1024;
    private static File file;

    static synchronized void initialize(Context context) {
        if(file!=null)return;file=new File(context.getFilesDir(),"first-draft-pocket.log");
        write("app-start","version="+BuildConfig.VERSION_NAME+" code="+BuildConfig.VERSION_CODE+" device="+Build.MANUFACTURER+" "+Build.MODEL+" sdk="+Build.VERSION.SDK_INT);
    }

    static synchronized void write(String event,String detail) {
        if(file==null)return;try {
            if(file.isFile()&&file.length()>MAX_BYTES){File old=new File(file.getParentFile(),"first-draft-pocket.previous.log");if(old.exists())old.delete();file.renameTo(old);}
            String safe=(detail==null?"":detail).replace('\r',' ').replace('\n',' ');
            String line=new SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSSZ",Locale.ROOT).format(new Date())+"\t"+event+"\t"+safe+"\n";
            try(FileOutputStream output=new FileOutputStream(file,true)){output.write(line.getBytes(StandardCharsets.UTF_8));}
        } catch(Exception ignored) {}
    }

    static synchronized String report(Context context,String state) {
        initialize(context);StringBuilder value=new StringBuilder("First Draft Pocket diagnostics\nVersion: ").append(BuildConfig.VERSION_NAME).append(" (").append(BuildConfig.VERSION_CODE).append(")\nDevice: ").append(Build.MANUFACTURER).append(' ').append(Build.MODEL).append(" · Android ").append(Build.VERSION.RELEASE).append("\nState: ").append(state).append("\n\nRecent events:\n");
        ArrayDeque<String> lines=new ArrayDeque<>();try(BufferedReader input=new BufferedReader(new FileReader(file))){String line;while((line=input.readLine())!=null){lines.addLast(line);if(lines.size()>80)lines.removeFirst();}}catch(Exception error){lines.add("Could not read diagnostic log: "+error.getMessage());}for(String line:lines)value.append(line).append('\n');return value.toString();
    }

    private PocketLog() {}
}
