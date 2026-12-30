namespace MusicLab;

public static class LibraryValidation
{
    public static void Check(LibraryData data)
    {
        void Require(bool valid,string message){if(!valid)throw new InvalidDataException("Invalid library: "+message);}
        bool Finite(params double[] values)=>values.All(double.IsFinite);
        if(data.Version>15)throw new NotSupportedException("This library needs a newer First Draft version. It has not been reset.");
        Require(data.Version is >=1 and <=15,"unsupported version.");
        Require(data.Projects!=null&&data.Writings!=null&&data.Inspirations!=null&&data.SocialCampaigns!=null&&data.SocialAssets!=null&&data.VideoPlans!=null&&data.Profiles!=null&&data.Settings?.TimingOffsets!=null,"missing project, writing, profile or creative-hub data.");
        var ids=new HashSet<string>();var takes=new HashSet<string>();
        Require(data.Stash is { Revision.Length:>0, Entries:not null, Receipts:not null },"missing Stash data.");
        var stashIds=new HashSet<string>();
        foreach(var entry in data.Stash!.Entries!)
            Require(entry!=null&&Guid.TryParseExact(entry.Id,"N",out _)&&stashIds.Add(entry.Id)&&
                !string.IsNullOrWhiteSpace(entry.Text)&&entry.Text.Length<=500_000&&entry.Syllables!=null&&
                entry.Title!=null&&entry.Song!=null&&entry.WritingId!=null&&entry.TargetId!=null&&
                double.IsFinite(entry.Bpm)&&entry.Bpm is >=0 and <=300,"invalid saved lyric passage.");
        var clipIds=new HashSet<string>();
        foreach(var entry in data.Stash.Entries)
            Require(entry.Voices!=null&&entry.Voices.All(v=>v!=null&&Guid.TryParseExact(v.Id,"N",out _)&&clipIds.Add(v.Id)&&
                v.Label!=null&&v.AudioId!=null&&v.TargetId!=null&&Finite(v.Start,v.Duration,v.Bpm)&&v.Duration is >0 and <=20.001&&
                v.Start>=0&&v.Bpm is >=0 and <=300),"invalid Stash voice.");
        foreach(var receipt in data.Stash.Receipts!)
            Require(receipt!=null&&Guid.TryParseExact(receipt.Id,"N",out _),"invalid Stash receipt.");
        var profileNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var googleSubjects=new HashSet<string>(StringComparer.Ordinal);
        foreach(var profile in data.Profiles!)Require(profile!=null&&profile.GoogleSubject!=null&&profile.GoogleSubject.Length<=255&&(profile.GoogleSubject.Length==0||googleSubjects.Add(profile.GoogleSubject)),"invalid or duplicate Google identity.");
        foreach(var profile in data.Profiles!)Require(profile!=null&&!string.IsNullOrWhiteSpace(profile.Id)&&ids.Add(profile.Id)&&!string.IsNullOrWhiteSpace(profile.Username)&&profileNames.Add(profile.Username)&&profile.Username.Length<=32&&profile.DisplayName!=null&&profile.DisplayName.Length is >=1 and <=60&&profile.PasswordSalt!=null&&profile.PasswordSalt.Length<=128&&profile.PasswordHash!=null&&profile.PasswordHash.Length<=128&&profile.PasswordIterations is >=100_000 and <=1_000_000,"invalid profile account.");
        Require(data.ActiveProfileId==null||data.Profiles.Any(x=>x.Id==data.ActiveProfileId),"active profile does not exist.");
        if(data.Version>=10)TerritoryValidation.Check(data);
        if(data.Version>=12)CommunityExperienceValidation.Check(data);
        if(data.Version>=13)CommunityProgressValidation.Check(data);
        ids.Clear();
        foreach(var p in data.Projects!)
        {
            Require(p!=null&&!string.IsNullOrWhiteSpace(p.Id)&&ids.Add(p.Id),"missing or duplicate project ID.");
            Require(p!.Name!=null&&p.BeatFile!=null&&p.Takes!=null&&p.Peaks!=null&&p.Spectrum!=null&&p.Filter!=null&&p.PerformerFilter!=null,"missing project fields.");
            Require(Finite(p.Duration,p.Anchor,p.Zoom,p.ViewStart,p.Bpm,p.GridOffset,p.LoopStart,p.LoopEnd,p.BeatGain,p.VocalGain)&&p.Duration>0&&p.Zoom>=1&&p.Peaks!.All(float.IsFinite)&&WaveformSpectrum.Valid(p.Spectrum),"invalid project timing or levels.");
            Require(VocalEffects.Valid(p.NewTakeEffects)&&p.Markers!=null,"invalid default vocal effects or sections.");
            if(p.Analysis is { } analysis)
            {
                Require(analysis.Version==1&&Finite(analysis.Bpm,analysis.AlternateBpm,analysis.TempoConfidence,analysis.KeyConfidence,analysis.IntegratedLufs,analysis.TruePeakDb),"invalid instrumental analysis.");
                Require(analysis.Beats!=null&&analysis.Downbeats!=null&&analysis.KeyRegions!=null&&analysis.Beats.All(x=>double.IsFinite(x)&&x>=0&&x<=p.Duration+.001)&&analysis.Downbeats.All(x=>double.IsFinite(x)&&x>=0&&x<=p.Duration+.001),"invalid beat analysis.");
                Require(analysis.KeyRegions!.All(r=>r!=null&&Finite(r.Start,r.End,r.Confidence)&&r.Start>=0&&r.End>r.Start&&r.End<=p.Duration+.001&&r.Key!=null&&r.Scale!=null),"invalid key regions.");
            }
            var markers=new HashSet<string>();
            foreach(var m in p.Markers!)Require(m!=null&&!string.IsNullOrWhiteSpace(m.Id)&&markers.Add(m.Id)&&!string.IsNullOrWhiteSpace(m.Name)&&m.Name.Length<=60&&double.IsFinite(m.Position)&&m.Position>=0&&m.Position<p.Duration,"invalid section marker.");
            Require(p.Comp!=null&&p.Comp.Count<=2000,"invalid comp.");
            foreach(var region in p.Comp!)DerivedAudio.Validate(region);
            foreach(var t in p.Takes!)
            {
                Require(t!=null&&!string.IsNullOrWhiteSpace(t.Id)&&takes.Add(t.Id),"missing or duplicate take ID.");
                Require(t!.Name!=null&&t.Performer!=null&&t.Performer.Length<=60&&t.File!=null&&t.CleanFile!=null&&t.RecordingMode!=null&&t.Words!=null&&t.Peaks!=null&&t.Spectrum!=null&&t.WordSyllables!=null,"missing take fields.");
                Require(t.UnadjustedStart==null||Math.Abs(t.UnadjustedStart.Value-t.Start)<=1.000001,"invalid manual timing correction.");
                Require(Finite(t.Start,t.Anchor,t.Duration,t.TrimStart,t.TrimEnd,t.Gain,t.EchoDelayMs,t.EchoReductionDb)&&t.Duration>=0&&t.TrimStart>=0&&t.TrimEnd>=t.TrimStart&&t.TrimEnd<=t.Duration+.000001&&t.EchoQuality is >=0 and <=100&&t.RecordingMode is "raw" or "headphones" or "speaker_clean"&&t.Peaks!.All(float.IsFinite)&&WaveformSpectrum.Valid(t.Spectrum),"invalid take timing or levels.");
                Require(t.Role is "vocal" or "instrument","invalid audio role.");
                if(t.Derivation is {} recipe){Require(recipe.Sources!=null&&recipe.Sources.Count<=2000,"invalid derivation.");foreach(var source in recipe.Sources!)DerivedAudio.Validate(source);}
                if(t.Melody is {} melody)Melody.Validate(melody,t.Duration);
                if(t.Transcript is {} transcript){DerivedAudio.Validate(transcript.Source);Require(transcript.Segments!=null&&transcript.Segments.Count<=20000,"invalid transcript.");foreach(var segment in transcript.Segments!)Require(Finite(segment.Start,segment.End)&&segment.Start>=0&&segment.End>=segment.Start&&segment.End<=transcript.Source.Duration+.1&&segment.Text!=null&&segment.Text.Length<=10000&&(segment.Correction==null||segment.Correction.Length<=10000),"invalid transcript segment.");}
                Require(VocalEffects.Valid(t.Effects),"invalid vocal effects.");
            }
        }
        ids.Clear();
        bool ValidLine(WritingLine? line)=>line!=null&&!string.IsNullOrWhiteSpace(line.Id)&&line.Id.Length<=64&&line.Alternatives!=null&&line.Alternatives.Count<=20&&line.Alternatives.All(a=>a!=null&&a.Length<=500&&!a.Contains('\r')&&!a.Contains('\n'))&&line.Syllables is null or >=1 and <=20&&(line.RhymeGroup==null||line.RhymeGroup.Length==1&&line.RhymeGroup[0] is >= 'A' and <= 'H');
        foreach(var w in data.Writings!)
        {
            Require(w!=null&&!string.IsNullOrWhiteSpace(w.Id)&&ids.Add(w.Id)&&w.Title!=null&&w.Text!=null&&w.Syllables!=null&&w.Lines!=null&&w.Revisions!=null,"missing or duplicate writing fields.");
            var writing=w!;var writingText=writing.Text!;var writingLines=writing.Lines!;var revisions=writing.Revisions!;
            Require(writing.Title!.Length<=1_000&&writingText.Length<=500_000&&writingLines.All(ValidLine)&&revisions.Count<=30,"invalid writing size or lyric line details.");
            Require(writing.OwnerProfileId==null||data.Profiles.Any(x=>x.Id==writing.OwnerProfileId),"writing profile does not exist.");
            if(data.Version>=3)Require(writingLines.Count==writingText.Replace("\r\n","\n").Replace('\r','\n').Split('\n').Length,"lyric line details no longer match the writing.");
            Require(revisions.All(r=>r!=null&&!string.IsNullOrWhiteSpace(r.Id)&&r.Id.Length<=64&&r.Text!=null&&r.Text.Length<=500_000&&r.Lines!=null&&r.Lines.Count==r.Text.Replace("\r\n","\n").Replace('\r','\n').Split('\n').Length&&r.Lines.All(ValidLine)),"invalid writing history.");
        }
        ids.Clear();
        foreach(var song in data.Inspirations!)
        {
            Require(song!=null&&!string.IsNullOrWhiteSpace(song.Id)&&ids.Add(song.Id)&&song.Artist!=null&&song.FeaturedArtists!=null&&song.Title!=null&&song.Album!=null&&song.Producer!=null&&song.CoverFile!=null&&song.AudioFile!=null&&song.AudioMime!=null&&song.AudioPeaks!=null&&song.AudioSpectrum!=null&&song.Loops!=null&&song.LineNotes!=null&&song.StemSets!=null&&song.Lyrics!=null&&song.Notes!=null&&song.Tags!=null&&song.Artist.Length<=300&&song.FeaturedArtists.Length<=300&&song.Title.Length<=300&&song.Album.Length<=300&&song.Producer.Length<=300&&song.CoverFile.Length<=500&&song.AudioFile.Length<=500&&song.AudioMime.Length<=100&&Finite(song.AudioDuration)&&song.AudioDuration>=0&&song.AudioPeaks.Count<=4096&&song.AudioPeaks.All(x=>float.IsFinite(x)&&x>=0)&&WaveformSpectrum.Valid(song.AudioSpectrum)&&song.Lyrics.Length<=1_000_000&&song.Notes.Length<=100_000&&song.Tags.Count<=50&&song.Tags.All(t=>t!=null&&t.Length<=80)&&song.Year is null or >=1000 and <=3000,"invalid inspiration reference.");
            var reference=song!;var loops=reference.Loops!;var annotations=reference.LineNotes!;
            var loopIds=new HashSet<string>();Require(loops.All(x=>x!=null&&!string.IsNullOrWhiteSpace(x.Id)&&loopIds.Add(x.Id)&&x.Name!=null&&x.Name.Length<=100&&Finite(x.Start,x.End)&&x.Start>=0&&x.End>x.Start+.05&&x.End<=reference.AudioDuration+.001),"invalid inspiration practice loop.");
            Require(annotations.Count<=10_000&&annotations.All(x=>x!=null&&x.Line>=0&&x.Syllables is null or >=1 and <=20&&x.Note!=null&&x.Note.Length<=2_000)&&annotations.Select(x=>x.Line).Distinct().Count()==annotations.Count,"invalid inspiration lyric annotation.");
            var stemSetIds=new HashSet<string>();
            bool ValidStem(InspirationStem? stem)=>stem!=null&&(stem.Name is "vocals" or "drums" or "bass" or "other" or "guitar" or "piano")&&stem.File!=null&&stem.File.Length<=500&&stem.Size>=0&&Finite(stem.Duration,stem.Gain)&&Math.Abs(stem.Duration-reference.AudioDuration)<.25&&stem.Gain is >=0 and <=2&&stem.Peaks!=null&&stem.Peaks.Count<=4096&&stem.Peaks.All(x=>float.IsFinite(x)&&x>=0)&&WaveformSpectrum.Valid(stem.Spectrum);
            bool ValidSet(InspirationStemSet? set)=>set!=null&&!string.IsNullOrWhiteSpace(set.Id)&&stemSetIds.Add(set.Id)&&(set.Mode is "clean" or "detailed")&&(set.Model is "htdemucs" or "htdemucs_6s")&&Finite(set.MasterGain)&&set.MasterGain is >=0 and <=2&&set.Stems!=null&&set.Stems.Count==(set.Mode=="clean"?4:6)&&set.Stems.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==set.Stems.Count&&set.Stems.All(ValidStem);
            Require(reference.StemSets!.Count<=2&&reference.StemSets.All(ValidSet),"invalid inspiration stem cache.");
        }
        ids.Clear();
        foreach(var campaign in data.SocialCampaigns!)Require(campaign!=null&&!string.IsNullOrWhiteSpace(campaign.Id)&&ids.Add(campaign.Id)&&!string.IsNullOrWhiteSpace(campaign.Name)&&campaign.Name.Length<=200,"invalid social campaign.");
        ids.Clear();
        foreach(var asset in data.SocialAssets!)
            Require(asset!=null&&!string.IsNullOrWhiteSpace(asset.Id)&&ids.Add(asset.Id)&&asset.Name!=null&&asset.File!=null&&asset.Kind is "image" or "video"&&asset.Mime!=null&&asset.Size>0&&asset.Width>=0&&asset.Height>=0&&double.IsFinite(asset.Duration)&&asset.Duration>=0&&(asset.CampaignId==null||data.SocialCampaigns.Any(c=>c.Id==asset.CampaignId))&&asset.Status is "idea" or "editing" or "ready" or "posted"&&asset.Caption!=null&&asset.Notes!=null&&asset.Tags!=null&&asset.Variant!=null&&asset.Name.Length<=500&&asset.File.Length<=500&&asset.Mime.Length<=100&&asset.Caption.Length<=100_000&&asset.Notes.Length<=100_000&&asset.Tags.Count<=50&&asset.Tags.All(t=>t!=null&&t.Length<=80),"invalid social asset.");
        ids.Clear();
        foreach(var plan in data.VideoPlans!)
        {
            Require(plan!=null&&!string.IsNullOrWhiteSpace(plan.Id)&&ids.Add(plan.Id)&&plan.Title!=null&&plan.Title.Length<=300&&plan.Notes!=null&&plan.Notes.Length<=100_000&&plan.View is "storyboard" or "timeline"&&Finite(plan.Playhead)&&plan.Playhead>=0&&(plan.LinkedProjectId==null||data.Projects.Any(p=>p.Id==plan.LinkedProjectId))&&plan.Scenes!=null&&plan.Assets!=null,"invalid video plan.");
            var sceneIds=new HashSet<string>();var assetIds=new HashSet<string>();
            foreach(var asset in plan!.Assets!)Require(asset!=null&&!string.IsNullOrWhiteSpace(asset.Id)&&assetIds.Add(asset.Id)&&asset.Name!=null&&asset.Name.Length<=500&&asset.File!=null&&asset.File.Length<=500&&asset.Kind is "image" or "video"&&asset.Mime!=null&&asset.Mime.Length<=100&&asset.Size>0&&asset.Width>=0&&asset.Height>=0&&Finite(asset.Duration)&&asset.Duration>=0,"invalid video visual.");
            foreach(var scene in plan.Scenes!)Require(scene!=null&&!string.IsNullOrWhiteSpace(scene.Id)&&sceneIds.Add(scene.Id)&&scene.Title!=null&&scene.Title.Length<=300&&Finite(scene.Start,scene.Duration)&&scene.Start>=0&&scene.Duration is >=.1 and <=3600&&scene.Aspect is "portrait" or "square" or "landscape" or "wide"&&scene.Notes!=null&&scene.Notes.Length<=100_000&&(scene.AssetId==null||assetIds.Contains(scene.AssetId))&&scene.DrawingJson!=null&&scene.DrawingJson.Length<=2_000_000,"invalid video scene.");
        }
        Require(data.Settings!.TimingOffsets.Values.All(double.IsFinite)&&Finite(data.Settings.WritingFontSize,data.Settings.WritingLineHeight,data.Settings.RecordLyricsWidth)&&data.Settings.WritingFontSize is >=16 and <=30&&data.Settings.WritingLineHeight is >=1.4 and <=2.4&&data.Settings.RecordLyricsWidth is >=320 and <=800&&data.Settings.WritingPageAlignment is "left" or "center"&&data.Settings.LyricFontFamily is "system" or "georgia" or "arial" or "calibri" or "cambria" or "consolas" or "courier" or "times" or "trebuchet" or "verdana"&&data.Settings.LyricPageTheme is "auto" or "paper" or "midnight" or "studio" or "sage" or "plum","invalid writing appearance.");
        Require(data.CurrentProjectId==null||data.Projects.Any(p=>p.Id==data.CurrentProjectId),"selected project does not exist.");
    }
}
