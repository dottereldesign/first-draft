namespace MusicLab;

public static class TerritoryValidation
{
    public static void CheckFiles(LibraryStore store)
    {
        static void Hash(string path,string expected,bool required)
        {
            if(!File.Exists(path))throw new InvalidDataException("Backup is missing territory audio. Your library was not changed.");
            if(string.IsNullOrEmpty(expected)&&!required)return; // Older mixes had no stored checksum.
            using var input=System.IO.File.OpenRead(path);
            string actual=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));
            if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Backup territory audio failed its integrity check. Your library was not changed.");
        }
        foreach(var r in store.Data.Territories.Recordings)
        {
            string original=store.PathFor(r.OriginalFile),mix=store.PathFor(r.MixFile);
            Hash(original,r.Sha256,true);Hash(mix,r.MixSha256,false);
            var raw=AudioData.Load(original);var rendered=AudioData.Load(mix);
            if(raw.Duration is <3 or >32||raw.Rate is <16000 or >96000||Math.Abs(rendered.Duration-r.Duration)>.01)
                throw new InvalidDataException("Backup territory audio does not match its saved duration.");
        }
        foreach(var u in store.Data.Territories.Uploads)
        {
            string partial=store.PathFor("territories/uploads/"+u.Id+".wav");
            if(!System.IO.File.Exists(partial))continue; // The phone may still own the only copy.
            long length=new FileInfo(partial).Length;
            if(u.Captured==null||length>u.Bytes)throw new InvalidDataException("Backup has an invalid territory upload.");
            if(length==u.Bytes)Hash(partial,u.Sha256,true);
        }
        foreach(var stem in store.Data.Territories.Experience.Stems)Hash(store.PathFor(stem.File),stem.Sha256,true);
        foreach(var p in store.Data.Profiles.Where(p=>p.AvatarFile.Length>0))
        {
            using var avatar=System.Drawing.Image.FromFile(store.PathFor(p.AvatarFile));
            if(avatar.Width!=256||avatar.Height!=256)throw new InvalidDataException("Backup has an invalid profile image.");
        }
    }
    public static void Check(LibraryData data)
    {
        static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool value){if(!value)throw new InvalidDataException("Invalid library: damaged territory data.");}
        static bool Id(string? value)=>Guid.TryParseExact(value,"N",out _);
        static bool Area(string? value)=>value!=null&&System.Text.RegularExpressions.Regex.IsMatch(value,"^linz-[0-9]{1,10}$");
        static bool File(string? value)=>value!=null&&value.StartsWith("territories/",StringComparison.Ordinal)&&!Path.IsPathRooted(value)&&!value.Contains(':')&&!value.Split('/','\\').Any(s=>s is "." or "..");
        var w=data.Territories;Require(w!=null&&Id(w.Id)&&w.Recordings!=null&&w.Uploads!=null&&w.Votes!=null&&w.Crowns!=null&&w.Blocks!=null&&w.Reports!=null&&w.Devices!=null);
        bool Profile(string id)=>data.Profiles.Any(p=>p.Id==id);
        Require(w.Crews!=null&&w.Memberships!=null&&w.Invites!=null&&w.CityId=="nz-christchurch"&&w.CityName=="Christchurch"&&w.CountryName=="New Zealand"&&w.CrownRulesVersion is 0 or 1);
        Require(w.Crews.Select(c=>c.Id).Distinct().Count()==w.Crews.Count&&w.Crews.Select(c=>c.Name.ToUpperInvariant()).Distinct().Count()==w.Crews.Count);
        foreach(var c in w.Crews)Require(Id(c.Id)&&c.Name!=null&&System.Text.RegularExpressions.Regex.IsMatch(c.Name,@"^[\p{L}\p{N}][\p{L}\p{N} _.-]{1,19}$")&&(c.Disbanded==null||c.Disbanded>=c.Created));
        Require(w.Memberships.Where(m=>m.Left==null).Select(m=>m.ProfileId).Distinct().Count()==w.Memberships.Count(m=>m.Left==null));
        foreach(var m in w.Memberships)Require(Profile(m.ProfileId)&&w.Crews.Any(c=>c.Id==m.CrewId&&(m.Left!=null||c.Disbanded==null))&&(m.Left==null||m.Left>=m.Joined));
        foreach(var c in w.Crews)Require(c.Disbanded!=null?!w.Memberships.Any(m=>m.CrewId==c.Id&&m.Left==null):w.Memberships.Count(m=>m.CrewId==c.Id&&m.Left==null&&m.Leader)==1);
        Require(w.Invites.Select(i=>i.Id).Distinct().Count()==w.Invites.Count);
        foreach(var i in w.Invites)Require(Id(i.Id)&&Profile(i.SenderId)&&Profile(i.RecipientId)&&i.SenderId!=i.RecipientId&&w.Crews.Any(c=>c.Id==i.CrewId)&&i.Expires>i.Created&&i.Status is "pending" or "accepted" or "declined" or "cancelled");
        foreach(var p in data.Profiles)Require(p.HomeCountry!=null&&p.HomeCity!=null&&p.HomeCity.Length<=80&&p.HomeTerritoryId!=null&&(p.HomeClaimed==null?p.HomeTerritoryId=="":Area(p.HomeTerritoryId)&&p.HomeCountry=="NZ"&&p.HomeCity=="Christchurch")&&(p.AvatarFile==""||File(p.AvatarFile)));
        Require(w!.Recordings.Select(r=>r.Id).Distinct().Count()==w.Recordings.Count);
        foreach(var r in w.Recordings)Require(Id(r.Id)&&Profile(r.ProfileId)&&Area(r.TerritoryId)&&r.Title is {Length:>0 and <=80}&&File(r.OriginalFile)&&File(r.MixFile)&&r.LowDataFile!=null&&(r.LowDataFile.Length==0||File(r.LowDataFile))&&r.Duration is >=3 and <=30&&VocalEffects.Valid(r.Voice)&&r.EntryRoute is "home" or "visit");
        foreach(var u in w.Uploads)Require(Id(u.Id)&&Profile(u.ProfileId)&&Area(u.TerritoryId)&&u.Title is {Length:>0 and <=80}&&VocalEffects.Valid(u.Voice)&&u.EntryRoute is "home" or "visit" or "practice"&&double.IsFinite(u.Offset)&&u.Offset is >=0 and <=3&&u.Bytes is >=0 and <=12500000);
        foreach(var u in w.Uploads){Require(u.Edits!=null&&u.Edits.Count<=20);foreach(var e in u.Edits.Append(new TerritoryDraftEdit{Voice=u.Voice,BeatGain=u.BeatGain,VocalGain=u.VocalGain,TrimStart=u.TrimStart,TrimEnd=u.TrimEnd}))Require(VocalEffects.Valid(e.Voice)&&double.IsFinite(e.BeatGain)&&e.BeatGain is >=0 and <=1.5&&double.IsFinite(e.VocalGain)&&e.VocalGain is >=0 and <=2&&double.IsFinite(e.TrimStart)&&e.TrimStart is >=0 and <=27&&double.IsFinite(e.TrimEnd)&&e.TrimEnd is >=3 and <=30&&e.TrimEnd-e.TrimStart>=3);}
        Require(w.Votes.Select(v=>(v.ProfileId,v.TerritoryId)).Distinct().Count()==w.Votes.Count);
        foreach(var v in w.Votes)Require(Profile(v.ProfileId)&&w.Recordings.Any(r=>r.Id==v.RecordingId&&!r.Removed&&r.TerritoryId==v.TerritoryId));
        Require(w.Crowns.Where(c=>c.Until==null).Select(c=>c.TerritoryId).Distinct().Count()==w.Crowns.Count(c=>c.Until==null));
        foreach(var c in w.Crowns)Require(Area(c.TerritoryId)&&w.Recordings.Any(r=>r.Id==c.RecordingId&&r.TerritoryId==c.TerritoryId)&&(c.Until==null||c.Until>=c.Since)&&c.ArtistName!=null&&c.CrewName!=null&&(c.CrewId==""||w.Crews.Any(x=>x.Id==c.CrewId)));
        foreach(var b in w.Blocks)Require(Profile(b.ProfileId)&&Profile(b.BlockedProfileId));
        foreach(var d in w.Devices)Require(Profile(d.ProfileId)&&d.Id is {Length:64}&&d.PublicKey is {Length:>100 and <2000});
        foreach(var r in w.Reports)Require(Id(r.Id)&&Profile(r.ReporterId)&&w.Recordings.Any(t=>t.Id==r.RecordingId)&&r.Reason is {Length:>0 and <=500}&&r.Resolution is "" or "kept" or "removed");
    }
}
