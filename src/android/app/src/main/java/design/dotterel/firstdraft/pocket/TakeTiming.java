package design.dotterel.firstdraft.pocket;

import java.util.Arrays;

final class TakeTiming {
    static double placement(long mic,long output,double estimate,int correctionMs){
        double position=mic!=0&&output!=0?(mic-output)*1e-9:estimate;
        if(!Double.isFinite(position)||Math.abs(position-estimate)>1.5)position=estimate;
        return Math.max(-2,position-correctionMs/1000.0);
    }

    // Compare short regions independently. A repeated beat or weak match must not
    // overwrite a previous calibration. Positive lag means move vocals earlier.
    static Integer residual(float[] reference,float[] captured){
        int[] matches=new int[5];
        int n=0;
        for(int k=0;k<5;k++){
            int start=1800+1400*k;
            if(start+1200>captured.length)break;
            double best=0,second=0;
            int peak=0;
            double[] scores=new double[2001];
            for(int lag=-800;lag<=1200;lag++){
                double xy=0,xx=0,yy=0;
                for(int i=start;i<start+1200;i++){
                    double x=reference[i+1200-lag],y=captured[i];
                    xy+=x*y;xx+=x*x;yy+=y*y;
                }
                double score=Math.abs(xy)/Math.sqrt(xx*yy+1e-18);
                scores[lag+800]=score;
                if(score>best){best=score;peak=lag;}
            }
            for(int j=0;j<scores.length;j++)if(Math.abs(j-800-peak)>20)second=Math.max(second,scores[j]);
            if(best>.17&&best>second*1.12)matches[n++]=peak;
        }
        if(n<3)return null;
        Arrays.sort(matches,0,n);
        int median=matches[n/2],agree=0;
        for(int i=0;i<n;i++)if(Math.abs(matches[i]-median)<=14)agree++;
        return agree>=3?Math.round(median/2f):null;
    }
}
