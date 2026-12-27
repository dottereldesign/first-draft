package design.dotterel.firstdraft.pocket;

import android.content.*;
import android.media.*;

final class RouteTiming {
    final String name,key;
    final boolean bluetooth,speaker;
    final SharedPreferences prefs;
    RouteTiming(Context context,String mode){
        AudioManager manager=context.getSystemService(AudioManager.class);
        AudioDeviceInfo selected=null;
        AudioDeviceInfo[] devices=manager.getDevices(AudioManager.GET_DEVICES_OUTPUTS);
        if(android.os.Build.VERSION.SDK_INT>=33){
            java.util.List<AudioDeviceInfo> active=manager.getAudioDevicesForAttributes(
                new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build());
            if(!active.isEmpty())selected=active.get(0);
        }
        if(selected==null)for(AudioDeviceInfo d:devices){
            int t=d.getType();
            if(t==AudioDeviceInfo.TYPE_BLUETOOTH_A2DP&&manager.isBluetoothA2dpOn()){selected=d;break;}
            if(t==3||t==4||t==11||t==22||t==26)selected=d;
        }
        int type=selected==null?2:selected.getType();
        bluetooth=type==8||type==7||type==26||type==27||type==30;
        speaker=type==2||type==24;
        String product=selected==null?"":String.valueOf(selected.getProductName());
        name=speaker?"Speaker":(bluetooth?"Bluetooth · ":"Wired / USB · ")+product;
        prefs=context.getSharedPreferences("audio-timing",Context.MODE_PRIVATE);
        key=mode+"-"+type+"-"+product+"-"+(selected==null?"":selected.getAddress());
    }
    int correction(){return prefs.getInt(key,0);}
    boolean saved(){return prefs.contains(key);}
    void set(int ms){prefs.edit().putInt(key,Math.max(-400,Math.min(600,ms))).apply();}
    void reset(){prefs.edit().remove(key).apply();}
    static float[] signal(LocalAudio source,double start,int size){
        float[] result=new float[size];
        float last=0;
        int width=source.rate/2000;
        for(int i=0;i<size;i++){
            int pos=(int)Math.round((start+i/2000.0)*source.rate);
            float value=0;
            for(int j=0;j<width;j++)value+=source.sample(pos+j,0)+source.sample(pos+j,1);
            result[i]=value-last;last=value;
        }
        return result;
    }
    static Integer measure(LocalAudio beat,LocalAudio mic,double baseline){
        return TakeTiming.residual(signal(beat,baseline-.6,12000),signal(mic,0,Math.min(9000,mic.getDuration()*2)));
    }
}
