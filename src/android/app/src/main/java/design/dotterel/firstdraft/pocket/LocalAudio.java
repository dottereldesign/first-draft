package design.dotterel.firstdraft.pocket;

import android.media.*;
import java.io.*;
import java.nio.*;
import java.nio.channels.FileChannel;

// Decoding and file I/O happen before playback. Mappings survive cache file replacement.
final class LocalAudio {
    private final ByteBuffer data;
    final int rate, channels, frames;
    private final int bytes;
    volatile float gain=1;
    LocalAudio(ByteBuffer pcm,int rate,int channels,int bytes)throws IOException{
        if(rate<8000||channels<1||channels>2||pcm.remaining()<channels*bytes)
            throw new IOException("Unsupported audio format");
        this.rate=rate;this.channels=channels;this.bytes=bytes;
        data=pcm.slice().order(ByteOrder.LITTLE_ENDIAN);
        frames=data.remaining()/(channels*bytes);
    }
    int getDuration(){return (int)Math.round(frames*1000.0/rate);}
    // Store the exact decoded samples on both devices. Neither codec padding
    // nor a second lossy encode can move a phone punch-in on the desktop.
    void saveWave(File file)throws IOException{
        int size=frames*channels*bytes;
        if((long)frames*channels>128_000_000L||rate>192000||getDuration()<50)
            throw new IOException("Choose a shorter mono or stereo audio file.");
        if(file.getParentFile().getUsableSpace()<size+32_000_000L)throw new IOException("Free space on your phone first.");
        ByteBuffer header=ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN);
        header.putInt(0x46464952).putInt(size+36).putInt(0x45564157).putInt(0x20746d66).putInt(16);
        header.putShort((short)(bytes==2?1:3)).putShort((short)channels).putInt(rate).putInt(rate*channels*bytes);
        header.putShort((short)(channels*bytes)).putShort((short)(bytes*8)).putInt(0x61746164).putInt(size);
        try(FileOutputStream out=new FileOutputStream(file)){
            out.write(header.array());
            ByteBuffer source=data.duplicate();source.limit(size);
            while(source.hasRemaining())out.getChannel().write(source);
            out.getFD().sync();
        }
    }
    void setVolume(float left,float right){gain=left;}
    float sample(int frame,int channel){
        if(frame<0||frame>=frames)return 0;
        int index=(frame*channels+(channels==1?0:channel))*bytes;
        return bytes==2?data.getShort(index)/32768f:data.getFloat(index);
    }
    void mix(float[] dest,int offset,int n,long start){
        float level=gain;
        if(level==0)return;
        for(int i=0;i<n;i++){
            long pos=(start+i)*rate;
            int a=(int)(pos/48000);
            float t=(pos%48000)/48000f;
            for(int c=0;c<2;c++){
                float v=sample(a,c);
                if(t!=0)v+=(sample(a+1,c)-v)*t;
                dest[(offset+i)*2+c]+=level*v;
            }
        }
    }
    private static ByteBuffer map(File file)throws IOException{
        try(FileInputStream in=new FileInputStream(file)){
            return in.getChannel().map(FileChannel.MapMode.READ_ONLY,0,file.length()).order(ByteOrder.LITTLE_ENDIAN);
        }
    }
    static LocalAudio read(File file)throws Exception{
        ByteBuffer b=map(file);
        if(b.remaining()>44&&b.getInt(0)==0x46464952&&b.getInt(8)==0x45564157){
            int rate=0,channels=0,bytes=0;
            for(int p=12;p<=b.limit()-8;){
                int id=b.getInt(p),size=b.getInt(p+4);p+=8;
                if(size<0||size>b.limit()-p)break;
                if(id==0x20746d66&&size>=16){
                    int format=b.getShort(p)&65535;
                    if(format==65534&&size>=40)format=b.getShort(p+24);
                    rate=b.getInt(p+4);channels=b.getShort(p+2);
                    int bits=b.getShort(p+14);
                    bytes=format==1&&bits==16?2:format==3&&bits==32?4:0;
                }
                if(id==0x61746164&&bytes!=0){
                    b.position(p);b.limit(p+size);return new LocalAudio(b,rate,channels,bytes);
                }
                p+=size+(size&1);
            }
        }
        return decode(file);
    }
    private static LocalAudio decode(File file)throws Exception{
        File temp=File.createTempFile("decode",".pcm",file.getParentFile());
        MediaExtractor ex=new MediaExtractor();
        MediaCodec codec=null;
        try{
            ex.setDataSource(file.getAbsolutePath());
            for(int i=0;i<ex.getTrackCount();i++){
                MediaFormat f=ex.getTrackFormat(i);
                String mime=f.getString(MediaFormat.KEY_MIME);
                if(mime==null||!mime.startsWith("audio/"))continue;
                ex.selectTrack(i);
                codec=MediaCodec.createDecoderByType(mime);
                codec.configure(f,null,null,0);codec.start();break;
            }
            if(codec==null)throw new IOException("No audio in this file");
            MediaCodec.BufferInfo info=new MediaCodec.BufferInfo();
            boolean eof=false;int stalled=0;
            try(FileOutputStream out=new FileOutputStream(temp)){
                while(true){
                    int in=eof?-1:codec.dequeueInputBuffer(10000);
                    if(in>=0){
                        int size=ex.readSampleData(codec.getInputBuffer(in),0);
                        eof=size<0;
                        codec.queueInputBuffer(in,0,Math.max(0,size),eof?0:ex.getSampleTime(),eof?MediaCodec.BUFFER_FLAG_END_OF_STREAM:0);
                        if(!eof)ex.advance();
                    }
                    int index=codec.dequeueOutputBuffer(info,10000);
                    if(index<0){
                        if(++stalled>1000)throw new IOException("Audio decoder timed out.");
                        continue;
                    }
                    stalled=0;
                    if(info.size>0){
                        if(out.getChannel().position()+info.size>512_000_000L)throw new IOException("Choose a smaller audio file.");
                        ByteBuffer pcm=codec.getOutputBuffer(index);
                        while(pcm.hasRemaining())out.getChannel().write(pcm);
                    }
                    codec.releaseOutputBuffer(index,false);
                    if((info.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0)break;
                }
            }
            MediaFormat fmt=codec.getOutputFormat();
            int encoding=fmt.containsKey(MediaFormat.KEY_PCM_ENCODING)?fmt.getInteger(MediaFormat.KEY_PCM_ENCODING):AudioFormat.ENCODING_PCM_16BIT;
            if(encoding!=AudioFormat.ENCODING_PCM_FLOAT&&encoding!=AudioFormat.ENCODING_PCM_16BIT)throw new IOException("Unsupported PCM encoding");
            return new LocalAudio(map(temp),fmt.getInteger(MediaFormat.KEY_SAMPLE_RATE),fmt.getInteger(MediaFormat.KEY_CHANNEL_COUNT),encoding==AudioFormat.ENCODING_PCM_FLOAT?4:2);
        }finally{if(codec!=null)codec.release();ex.release();temp.delete();}
    }
}
