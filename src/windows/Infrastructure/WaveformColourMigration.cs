namespace MusicLab;

public sealed partial class LibraryStore
{
    bool EnsureWaveformSpectra(bool force=false)
    {
        bool changed=false;
        void Fill(string relative,Action<WaveformData> apply,int count=1600)
        {
            if(string.IsNullOrWhiteSpace(relative))return;
            try
            {
                string path=PathFor(relative);if(!File.Exists(path))return;
                apply(AudioData.Load(path).Waveform(count));changed=true;
            }
            catch{/* Missing legacy media stays recoverable through the existing UI. */}
        }
        foreach(var project in Data.Projects)
        {
            if(force||!WaveformSpectrum.Valid(project.Spectrum)||project.Spectrum.Length==0)Fill(project.BeatFile,w=>{project.Peaks=w.Peaks;project.Spectrum=w.Spectrum;});
            foreach(var take in project.Takes)
                if(force||!WaveformSpectrum.Valid(take.Spectrum)||take.Spectrum.Length==0)Fill(take.File,w=>{take.Peaks=w.Peaks;take.Spectrum=w.Spectrum;});
        }
        foreach(var song in Data.Inspirations)
        {
            if(force||!WaveformSpectrum.Valid(song.AudioSpectrum)||song.AudioSpectrum.Length==0)Fill(song.AudioFile,w=>{song.AudioPeaks=[..w.Peaks];song.AudioSpectrum=w.Spectrum;},1800);
            foreach(var stem in song.StemSets.SelectMany(x=>x.Stems))
                if(force||!WaveformSpectrum.Valid(stem.Spectrum)||stem.Spectrum.Length==0)Fill(stem.File,w=>{stem.Peaks=[..w.Peaks];stem.Spectrum=w.Spectrum;},1800);
        }
        return changed;
    }
}
