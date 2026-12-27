using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    object ReviewSignals(Session s)
    {
        RequireModerator(s);var signals=new List<(string key,string title,string evidence)>();
        foreach(var d in World.Devices.Where(d=>d.Approved).GroupBy(d=>d.Id).Where(g=>g.Select(d=>d.ProfileId).Distinct().Count()>1).Take(50))signals.Add(("device-"+d.Key,"A phone is approved for several accounts",d.Count()+" approved account links. Shared phones can be legitimate; review context before acting."));
        foreach(var r in World.Votes.Where(v=>v.Updated>=Now.AddMinutes(-10)).GroupBy(v=>v.RecordingId).Where(g=>g.Count()>=8).Take(50))signals.Add(("votes-"+r.Key+"-"+Now.ToString("yyyyMMddHH"),"A recording received a concentrated vote burst",r.Count()+" current votes updated within ten minutes. A real event can produce this pattern."));
        foreach(var g in World.Reports.Where(r=>r.Created>=Now.AddDays(-1)).GroupBy(r=>r.RecordingId).Where(g=>g.Count()>=3).Take(50))signals.Add(("reports-"+g.Key+"-"+Now.ToString("yyyyMMdd"),"Several reports need a joint review",g.Count()+" reports in 24 hours. Review the content and reasons; volume alone is not proof."));
        return new{signals=signals.Select(x=>new{x.key,x.title,x.evidence,lastReview=Experience.Audit.LastOrDefault(a=>a.Action=="risk-review"&&a.SubjectId==x.key)?.Reason}),automaticPenalties=false,exactLocations=false};
    }
    object RecordRiskReview(Session s,JsonElement a)
    {
        RequireModerator(s);string key=Clean(S(a,"key"),128,"review key"),reason=Clean(S(a,"reason"),1000,"review outcome");Audit(s,"risk-review",key,reason);return new{ok=true};
    }
}
