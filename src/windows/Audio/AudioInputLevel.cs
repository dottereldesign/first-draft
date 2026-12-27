namespace MusicLab;

public static class AudioInputLevel
{
    public static (double Peak,double Rms) Measure(byte[] bytes,int count)
    {
        if(count<0||count>bytes.Length)throw new ArgumentOutOfRangeException(nameof(count));
        int samples=count/2;double peak=0,sum=0;
        for(int i=0;i<samples;i++){double value=(short)(bytes[i*2]|bytes[i*2+1]<<8)/32768d;peak=Math.Max(peak,Math.Abs(value));sum+=value*value;}
        return (peak,samples==0?0:Math.Sqrt(sum/samples));
    }
}
