using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService
{
    object MyReports(Session s) => new
    {
        reports = World.Reports.Where(r => r.ReporterId == s.ProfileId || World.Recordings.Any(t => t.Id == r.RecordingId && t.ProfileId == s.ProfileId))
            .OrderByDescending(r => r.Created).Take(100).Select(r => new { id = r.Id, recordingId = r.RecordingId, title = World.Recordings.Find(t => t.Id == r.RecordingId)?.Title, reason = r.Reason, resolution = r.Resolution, created = r.Created, owned = World.Recordings.Any(t => t.Id == r.RecordingId && t.ProfileId == s.ProfileId), response = r.Response }),
        appeals = Experience.Appeals.Where(a => a.ProfileId == s.ProfileId).OrderByDescending(a => a.Created).Take(100)
    };
    object Appeal(Session s, JsonElement a)
    {
        var report = World.Reports.FirstOrDefault(r => r.Id == S(a, "reportId")) ?? throw new InvalidDataException("Report not found.");
        if (report.Resolution.Length == 0 || (report.ReporterId != s.ProfileId && !World.Recordings.Any(r => r.Id == report.RecordingId && r.ProfileId == s.ProfileId))) throw new UnauthorizedAccessException("Appeals are available to the affected artist or reporter after a decision.");
        string reason = Clean(S(a, "reason"), 1000, "appeal reason");
        if (Experience.Appeals.Any(x => x.ProfileId == s.ProfileId && x.ReportId == report.Id && x.Resolved == null)) return MyReports(s);
        Limit("appeal:" + s.ProfileId, 5, TimeSpan.FromHours(24)); Experience.Appeals.Add(new() { ProfileId = s.ProfileId, ReportId = report.Id, Reason = reason, Created = Now }); Audit(s, "appeal", report.Id); return MyReports(s);
    }
    object ResolveAppeal(Session s, JsonElement a)
    {
        RequireModerator(s); var appeal = Experience.Appeals.FirstOrDefault(x => x.Id == S(a, "id")) ?? throw new InvalidDataException("Appeal not found.");
        if (appeal.Resolved != null) return new { ok = true };
        string response = Clean(S(a, "response"), 1000, "decision reason"); var report = World.Reports.Single(r => r.Id == appeal.ReportId);
        bool restore = B(a, "restore");
        if (restore)
        {
            var r = World.Recordings.Single(r => r.Id == report.RecordingId);
            if (!File.Exists(store.PathFor(r.MixFile))) throw new InvalidOperationException("The audio is unavailable; recover it before reinstatement.");
            r.Removed = false; Recount(r.TerritoryId); report.Resolution = "kept";
        }
        appeal.Outcome = restore ? "reinstated" : "upheld"; appeal.Response = response; appeal.Resolved = Now; report.Response = response;
        Audit(s, "resolve-appeal", appeal.Id, response); return new { ok = true, outcome = appeal.Outcome };
    }
    object MySessions(Session s, string token) => new
    {
        sessions = sessions.Where(x => x.Value.ProfileId == s.ProfileId && x.Value.Expires > Now).Select(x => new { id = x.Value.Id, current = x.Key == token, expires = x.Value.Expires, host = x.Value.Moderator }),
        devices = World.Devices.Where(x => x.ProfileId == s.ProfileId).Select(x => new { id = x.Id, code = x.Id[..8].ToUpperInvariant(), approved = x.Approved, approvedAt = x.ApprovedAt })
    };
    object ExportProfile(Session s)
    {
        var p = Profile(s);
        return new
        {
            format = "boroloud-profile-v1", exported = Now, worldId = World.Id,
            profile = new { p.Id, p.Username, p.DisplayName, p.HomeCountry, p.HomeCity, p.HomeTerritoryId, p.HomeClaimed },
            preferences = Preferences(s.ProfileId),
            privateDrafts=World.Uploads.Where(u=>u.ProfileId==s.ProfileId).Select(u=>new{u.Id,u.Title,u.BeatId,u.Voice,u.BeatGain,u.VocalGain,u.TrimStart,u.TrimEnd,u.Sha256,u.Bytes,u.Captured,u.EntryRoute}),
            recordings = World.Recordings.Where(r => r.ProfileId == s.ProfileId).Select(r => new { r.Id, r.Title, r.TerritoryId, r.Created, r.Duration, r.Credits, r.Genre, r.Removed, r.Sha256, r.MixSha256 }),
            writings = store.Data.Writings.Where(w => w.OwnerProfileId == s.ProfileId).Select(w => new { w.Id, w.Title, w.Text }),
            votes = World.Votes.Where(v => v.ProfileId == s.ProfileId), memberships = World.Memberships.Where(m => m.ProfileId == s.ProfileId),
            promotionConsents=Experience.PromotionConsents.Where(c=>c.ProfileId==s.ProfileId),nominations=Experience.Nominations.Where(n=>n.ProfileId==s.ProfileId),listings=Experience.Listings.Where(l=>l.OwnerId==s.ProfileId),corrections=Experience.Corrections.Where(c=>c.ProfileId==s.ProfileId),remixPermissions=Experience.RemixPermissions.Where(p=>p.OwnerId==s.ProfileId||p.RecipientId==s.ProfileId),queues=Experience.Queues.Where(q=>q.ProfileId==s.ProfileId),referrals=Experience.Referrals.Where(r=>r.ProfileId==s.ProfileId||r.ReferrerId==s.ProfileId),credits=Experience.Credits.Where(c=>c.ProfileId==s.ProfileId),notices=Experience.Notices.Where(n=>n.ProfileId==s.ProfileId), listens = Experience.Listens.Where(l => l.ProfileId == s.ProfileId), reports = World.Reports.Where(r => r.ReporterId == s.ProfileId), appeals = Experience.Appeals.Where(a => a.ProfileId == s.ProfileId),
            rematches = Experience.Rematches.Where(r=>r.SenderId==s.ProfileId||r.RecipientId==s.ProfileId),
            guestPasses = Experience.GuestPasses.Where(g=>g.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==g.ItemId&&i.OwnerId==s.ProfileId)).Select(g=>new{g.Id,g.ItemId,g.ProfileId,g.Created,g.Expires,g.Accepted,g.Revoked}),
            stems = Experience.Stems.Where(x=>x.ProfileId==s.ProfileId).Select(x=>new{x.Id,x.ItemId,x.Title,x.Duration,x.Created,x.Sha256}), items = Experience.Items.Where(i => i.OwnerId == s.ProfileId), agreements = Experience.Agreements.Where(a => a.ProfileId == s.ProfileId), grants = Experience.Grants.Where(g => g.ProfileId == s.ProfileId),
            audio = "This portable JSON includes metadata and your lyrics. Use the profile ZIP for originals saved on this host; phone-only WAV drafts must be exported from that phone. Credentials and other people's private files are excluded."
        };
    }
    object PilotDashboard()
    {
        var audio = World.Recordings.SelectMany(r => new[] { r.OriginalFile, r.MixFile, r.LowDataFile }.Where(f=>f.Length>0)).Distinct().Select(file => store.PathFor(file)).Where(File.Exists).Sum(path => new FileInfo(path).Length);
        return new
        {
            localOnly = true, paymentsEnabled = false, accounts = store.Data.Profiles.Count(p=>!p.Deleted), recordings = World.Recordings.Count(r => !r.Removed), claimedSuburbs = World.Crowns.Count(c => c.Until == null), votes = World.Votes.Count,
            reportsOpen = World.Reports.Count(r => r.Resolution == ""), appealsOpen = Experience.Appeals.Count(a => a.Resolved == null), audioBytes = audio,
            oldestOpenReportHours=World.Reports.Where(r=>r.Resolution=="").Select(r=>(double?)(Now-r.Created).TotalHours).Max(),
            averageReviewHours=World.Reports.Where(r=>r.Resolved!=null).Select(r=>(double?)(r.Resolved!.Value-r.Created).TotalHours).Average(),
            appealReversals=Experience.Appeals.Count(a=>a.Outcome=="reinstated"),
            repeatReportedTracks=World.Reports.GroupBy(r=>r.RecordingId).Count(g=>g.Count()>=3),
            exposure = new{consentingProfiles=Experience.Exposures.Select(e=>e.ProfileId).Distinct().Count(),uniqueDailyImpressions=Experience.Exposures.Count,tracksReached=Experience.Exposures.Select(e=>e.RecordingId).Distinct().Count(),noScoreEffect=true},
            reports = World.Reports.Count, reportDecisions = World.Reports.Count(r => r.Resolution != ""),
            appeals = Experience.Appeals.Where(a => a.Resolved == null).OrderBy(a => a.Created).Take(100),
            audit = Experience.Audit.OrderByDescending(a => a.At).Take(100),
            founders = Experience.Grants.Where(g => g.Benefit == "founder-core" && g.Revoked == null).Select(g => new { g.Id, g.Seat, g.Created, artist = Artist(store.Data.Profiles.Single(p => p.Id == g.ProfileId)) }),
            accountsForGrants = store.Data.Profiles.Where(p=>!p.Deleted).Select(p => new { p.Id, p.Username, p.DisplayName }),
            costNote = "Local disk usage only. No hosting bill, payment processor, paid API or campaign is connected. Cloud cost forecasts require an actual provider quote."
        };
    }
    object Benefits(Session s) => new
    {
        paymentsEnabled = false, localOnly = true, competitiveFeaturesFree = true,
        grants = Experience.Grants.Where(g => g.ProfileId == s.ProfileId).OrderBy(g => g.Created),
        availableNow = new[] { "All local competitive tools", "Studio and original exports", "Profile palettes", "Private practice and crew planning" },
        founderTermsVersion = "local-pilot-1", founderScope = "A local pilot grant reserves a reviewed founder seat in this world. No paid subscription or promise of all future third-party services is created. Public Founder Core terms must be finalised before advertising.",
        paidActivation = "Not connected. No card, charge, trial or automatic conversion."
    };
    object GrantFounder(Session s, JsonElement a)
    {
        RequireModerator(s); string profile = S(a, "profileId"); if (!store.Data.Profiles.Any(p => p.Id == profile && !p.Deleted)) throw new InvalidDataException("Choose a profile on this host.");
        var existing = Experience.Grants.FirstOrDefault(g => g.ProfileId == profile && g.Benefit == "founder-core"); if (existing != null) return new { id = existing.Id, seat = existing.Seat, restored = existing.Revoked == null };
        if (!B(a, "reviewedPerson") || !B(a, "sessionAndFeedback") || !B(a, "localTerms")) throw new InvalidOperationException("Confirm one-person review, pilot participation and honest feedback, and the local-only grant terms.");
        int seat = Math.Max(Experience.LastFounderSeat,Experience.Grants.Where(g => g.Benefit == "founder-core").Select(g => g.Seat).DefaultIfEmpty(0).Max()) + 1;
        if (seat > 100) throw new InvalidOperationException("All 100 founder seats in this world have been allocated.");
        string reason = Clean(S(a, "reason"), 500, "eligibility note without sensitive personal information");
        var grant = new CommunityGrant { ProfileId = profile, Benefit = "founder-core", Reason = reason, Created = Now, Seat = seat };
        Experience.Grants.Add(grant);Experience.LastFounderSeat=seat; Audit(s, "grant-founder", grant.Id, reason); return new { id = grant.Id, seat = grant.Seat, localOnly = true };
    }
    static object CommunityRules() => new
    {
        version = "1.0", effective = "2026-09-06", scope = "Christchurch local pilot",
        rules = new[] { "Listen and view rankings anywhere this world is reachable.", "One permanent home: submit for it from anywhere; home never grants remote votes.", "Fresh approved phone presence permits visiting submissions and voting in that suburb.", "One active vote per account per suburb; move it while present. You cannot vote for yourself.", "An empty suburb's first eligible recording is champion at zero votes. A challenger needs more votes. Ties retain the incumbent.", "Crew: current suburbs held, then member recording votes. City: individual recordings.", "Competition stays free. No purchased votes, location bypass, crown boost or ranked exposure.", "Use safe public places. No trespass, driving interaction, harassment or confrontation.", "Location fixes are transient. The map does not show live people or exact routes.", "Local host device approval reduces abuse; GPS and Google identity cannot guarantee honest presence or one person per account." },
        history = new[] { new { version = "1.0", change = "Documented existing local rules; no vote reset or membership cooldown introduced." } }
    };
}
