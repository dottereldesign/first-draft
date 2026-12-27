using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

public sealed partial class TerritoryService
{
    CrewMembership? Membership(string profile)=>World.Memberships.SingleOrDefault(m=>m.ProfileId==profile&&m.Left==null);
    Crew? CrewFor(string profile)=>Membership(profile) is {} m?World.Crews.Single(c=>c.Id==m.CrewId&&c.Disbanded==null):null;
    public object? CrewIdentity(string profile)=>CrewFor(profile) is {} c?new{id=c.Id,name=c.Name}:null;
    string ArtistName(AppProfile p)=>p.DisplayName+(CrewFor(p.Id) is {} c?"["+c.Name+"]":"");
    bool PendingInvite(CrewInvite i)=>i.Status=="pending"&&i.Expires>Now&&World.Crews.Any(c=>c.Id==i.CrewId&&c.Disbanded==null)&&World.Memberships.Any(m=>m.CrewId==i.CrewId&&m.ProfileId==i.SenderId&&m.Left==null&&(m.Leader||m.Organiser));
    object InvitePublic(CrewInvite i)=>new{id=i.Id,crewId=i.CrewId,crewName=World.Crews.Single(c=>c.Id==i.CrewId).Name,sender=Artist(store.Data.Profiles.Single(p=>p.Id==i.SenderId)),recipient=Artist(store.Data.Profiles.Single(p=>p.Id==i.RecipientId)),expires=i.Expires};
    Crew RequireCrew(string id)=>World.Crews.SingleOrDefault(c=>c.Id==id&&c.Disbanded==null)??throw new InvalidOperationException("That crew is no longer active.");
    Crew Lead(Session s,string id){var c=RequireCrew(id);if(!World.Memberships.Any(m=>m.CrewId==id&&m.ProfileId==s.ProfileId&&m.Left==null&&m.Leader))throw new UnauthorizedAccessException("Only this crew's leader can do that.");return c;}
    HashSet<string> Members(string crew)=>World.Memberships.Where(m=>m.CrewId==crew&&m.Left==null).Select(m=>m.ProfileId).ToHashSet();
    object CrewSummary(Crew c)
    {
        var members=Members(c.Id);var recordings=World.Recordings.Where(r=>!r.Removed&&members.Contains(r.ProfileId)).Select(r=>r.Id).ToHashSet();
        return new{id=c.Id,name=c.Name,members=members.Count,crowns=World.Crowns.Count(x=>x.Until==null&&recordings.Contains(x.RecordingId)),votes=World.Votes.Count(v=>recordings.Contains(v.RecordingId))};
    }
    object CrewDetail(string id,string? viewer)
    {
        var c=RequireCrew(id);var members=Members(id);
        return new{crew=CrewSummary(c),leader=World.Memberships.Single(m=>m.CrewId==id&&m.Left==null&&m.Leader).ProfileId,
            roster=World.Memberships.Where(m=>m.CrewId==id&&m.Left==null).Select(m=>new{artist=Artist(store.Data.Profiles.Single(p=>p.Id==m.ProfileId)),leader=m.Leader,organiser=m.Organiser,joined=m.Joined}),
            suburbs=catalog.Areas.Where(a=>Champion(a.Id) is {} r&&members.Contains(r.ProfileId)).Select(a=>new{id=a.Id,name=a.Name,champion=ChampionPublic(a.Id,viewer)}),
            recordings=World.Recordings.Where(r=>VisibleRecording(r,viewer)&&members.Contains(r.ProfileId)).OrderByDescending(r=>Votes(r.Id)).ThenBy(r=>r.Created).Take(50).Select(r=>RecordingPublic(r,viewer))};
    }
    object MyCrew(Session s)
    {
        var c=CrewFor(s.ProfileId);return new{crew=c==null?null:CrewDetail(c.Id,s.ProfileId),invitations=World.Invites.Where(i=>i.RecipientId==s.ProfileId&&PendingInvite(i)).Select(InvitePublic),sent=c!=null&&Organises(s.ProfileId,c.Id)?World.Invites.Where(i=>i.CrewId==c.Id&&PendingInvite(i)).Select(InvitePublic):[]};
    }
    object CrewCommand(string action,Session s,JsonElement a)
    {
        if(action=="myCrew")return MyCrew(s);
        if(action=="createCrew")
        {
            if(Membership(s.ProfileId)!=null)throw new InvalidOperationException("Leave your current crew before creating another.");
            string name=S(a,"name").Trim().Normalize();if(!Regex.IsMatch(name,@"^[\p{L}\p{N}][\p{L}\p{N} _.-]{1,19}$"))throw new InvalidDataException("Use 2–20 letters, numbers, spaces, dots, dashes or underscores for the crew name.");
            if(World.Crews.Any(c=>c.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("That crew name is already taken.");
            Limit("createCrew:"+s.ProfileId,4,TimeSpan.FromHours(1));var c=new Crew{Name=name,Created=Now};World.Crews.Add(c);World.Memberships.Add(new(){CrewId=c.Id,ProfileId=s.ProfileId,Leader=true,Joined=Now});CancelOtherInvites(s.ProfileId);return MyCrew(s);
        }
        if(action is "acceptCrewInvite" or "declineCrewInvite")
        {
            var i=World.Invites.SingleOrDefault(i=>i.Id==S(a,"id")&&i.RecipientId==s.ProfileId)??throw new UnauthorizedAccessException("This invitation is not addressed to you.");
            if(i.Status=="accepted"&&action=="acceptCrewInvite"&&Membership(s.ProfileId)?.CrewId==i.CrewId)return MyCrew(s);
            if(!PendingInvite(i))throw new InvalidOperationException("This invitation has expired or been cancelled.");
            if(action=="declineCrewInvite"){i.Status="declined";return MyCrew(s);}
            if(Membership(s.ProfileId)!=null)throw new InvalidOperationException("Leave your current crew before accepting another invitation.");
            i.Status="accepted";World.Memberships.Add(new(){CrewId=i.CrewId,ProfileId=s.ProfileId,Joined=Now});CancelOtherInvites(s.ProfileId);return MyCrew(s);
        }
        string crewId=S(a,"crewId");
        if(action=="leaveCrew")
        {
            var m=Membership(s.ProfileId);if(m==null||m.CrewId!=crewId)throw new InvalidOperationException("You are not in that crew.");
            if(m.Leader)throw new InvalidOperationException("Transfer leadership before leaving, or disband your crew.");m.Left=Now;return MyCrew(s);
        }
        var crew=action is "inviteCrew" or "cancelCrewInvite"?RequireCrew(crewId):Lead(s,crewId);if(action is "inviteCrew" or "cancelCrewInvite"&&!Organises(s.ProfileId,crewId))throw new UnauthorizedAccessException("Only a crew organiser or leader can manage invitations.");
        if(action=="inviteCrew")
        {
            var p=store.Data.Profiles.SingleOrDefault(p=>!p.Deleted&&p.Username.Equals(S(a,"username").Trim(),StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException("No profile with that username exists on this host.");
            if(p.Id==s.ProfileId||Membership(p.Id)?.CrewId==crewId)throw new InvalidOperationException("That person is already in your crew.");
            if(World.Invites.Any(i=>i.CrewId==crewId&&i.RecipientId==p.Id&&PendingInvite(i)))return MyCrew(s);
            Limit("crewInvite:"+s.ProfileId,20,TimeSpan.FromHours(1));World.Invites.Add(new(){CrewId=crewId,SenderId=s.ProfileId,RecipientId=p.Id,Created=Now,Expires=Now.AddDays(7)});
        }
        else if(action=="cancelCrewInvite")
        {
            var i=World.Invites.SingleOrDefault(i=>i.Id==S(a,"id")&&i.CrewId==crewId)??throw new InvalidDataException("Invitation not found.");if(i.Status=="pending")i.Status="cancelled";
        }
        else if(action is "removeCrewMember" or "transferCrew")
        {
            var m=World.Memberships.SingleOrDefault(m=>m.CrewId==crewId&&m.ProfileId==S(a,"profileId")&&m.Left==null)??throw new InvalidDataException("That member is no longer in this crew.");
            if(m.ProfileId==s.ProfileId)throw new InvalidOperationException("Choose another member.");
            if(action=="removeCrewMember")m.Left=Now;
            else{Membership(s.ProfileId)!.Leader=false;m.Leader=true;foreach(var i in World.Invites.Where(i=>i.CrewId==crewId&&i.Status=="pending"))i.Status="cancelled";}
        }
        else if(action=="disbandCrew")
        {
            if(!B(a,"confirm"))throw new InvalidOperationException("Confirm that you want to disband this crew.");
            crew.Disbanded=Now;foreach(var m in World.Memberships.Where(m=>m.CrewId==crewId&&m.Left==null)){m.Left=Now;m.Leader=false;}foreach(var i in World.Invites.Where(i=>i.CrewId==crewId&&i.Status=="pending"))i.Status="cancelled";
        }
        else throw new InvalidDataException("Unknown crew action.");
        return MyCrew(s);
    }
    void CancelOtherInvites(string profile){foreach(var i in World.Invites.Where(i=>i.RecipientId==profile&&i.Status=="pending"))i.Status="cancelled";}
    object Leaderboard(JsonElement a,string token)
    {
        string? viewer=null;try{viewer=Authenticate(token).ProfileId;}catch(UnauthorizedAccessException){}
        if(S(a,"cityId",World.CityId)!=World.CityId)throw new InvalidOperationException("This city is coming soon.");
        string tab=S(a,"tab","suburb"),query=S(a,"query").Trim();int page=Math.Max(0,(int)Math.Clamp(N(a,"page"),0,100000)),size=25;
        bool Match(string text)=>text.Contains(query,StringComparison.OrdinalIgnoreCase);
        var rows=new List<(int A,int B,string Key,object Item)>();
        if(tab=="suburb")foreach(var area in catalog.Areas){var r=Champion(area.Id);rows.Add((r==null?-1:Votes(r.Id),0,area.Name,new{territoryId=area.Id,name=area.Name,claimed=r!=null,champion=ChampionPublic(area.Id,viewer),hiddenChampion=r!=null&&!VisibleRecording(r,viewer),votes=r==null?0:Votes(r.Id),since=World.Crowns.LastOrDefault(c=>c.TerritoryId==area.Id&&c.Until==null)?.Since}));}
        else if(tab=="city")foreach(var r in World.Recordings.Where(r=>!r.Removed)){var p=store.Data.Profiles.Single(p=>p.Id==r.ProfileId);rows.Add((Votes(r.Id),0,r.Created.ToString("O")+r.Id,new{track=RecordingPublic(r,viewer),hidden=!VisibleRecording(r,viewer),search=r.Title+" "+ArtistName(p)+" "+catalog.Get(r.TerritoryId).Name}));}
        else if(tab=="crew")foreach(var c in World.Crews.Where(c=>c.Disbanded==null)){var summary=JsonSerializer.SerializeToElement(CrewSummary(c));rows.Add((summary.GetProperty("crowns").GetInt32(),summary.GetProperty("votes").GetInt32(),c.Name,new{crew=summary}));}
        else throw new InvalidDataException("Choose Suburb, Crew or City.");
        var ordered=rows.OrderByDescending(x=>x.A).ThenByDescending(x=>x.B).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).ToArray();int rank=0;var visible=new List<object>();
        for(int i=0;i<ordered.Length;i++){var row=ordered[i];if(i==0||row.A!=ordered[i-1].A||row.B!=ordered[i-1].B)rank=i+1;var item=JsonSerializer.SerializeToElement(row.Item);if(tab=="city"&&item.GetProperty("hidden").GetBoolean())continue;string search=tab=="suburb"?item.GetProperty("name").GetString()!:tab=="crew"?item.GetProperty("crew").GetProperty("name").GetString()!:item.GetProperty("search").GetString()!;if(Match(search))visible.Add(new{rank=row.A<0?(int?)null:rank,data=item});}
        return new{tab,cityId=World.CityId,cityName=World.CityName,total=visible.Count,page,pageSize=tab=="suburb"?88:size,rows=tab=="suburb"?visible:visible.Skip(page*size).Take(size)};
    }
}
