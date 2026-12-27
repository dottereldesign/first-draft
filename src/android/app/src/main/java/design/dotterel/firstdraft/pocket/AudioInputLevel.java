package design.dotterel.firstdraft.pocket;

final class AudioInputLevel {
    static double[] measure(byte[] bytes,int count){
        if(count<0||count>bytes.length)throw new IllegalArgumentException("Invalid PCM byte count.");
        int samples=count/2;double peak=0,sum=0;
        for(int i=0;i<samples;i++){double value=(short)((bytes[i*2]&255)|(bytes[i*2+1]<<8))/32768d;peak=Math.max(peak,Math.abs(value));sum+=value*value;}
        return new double[]{peak,samples==0?0:Math.sqrt(sum/samples)};
    }
}
