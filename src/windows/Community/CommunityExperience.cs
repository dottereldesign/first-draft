using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService
{
    CommunityExperience Experience => World.Experience;
    static readonly HashSet<string> ExperienceMutations = ["withdrawReferral", "followListing", "agreePromotion", "saveListing", "listingAction", "correctListing", "resolveCorrection", "nominateCity", "grantRemix", "attachRemix", "revokeRemix", "withdrawContribution", "saveQueue", "createLink", "acceptLink", "revokeLink", "activateReferral", "inviteCredit", "replyCredit", "exposure", "archiveSeason", "deliverNotices", "createRematch", "replyRematch", "recordRiskReview", "createGuestPass", "acceptGuestPass", "revokeGuestPass", "attachStem", "removeStem", "setCrewRole", "beatVote", "editDraft", "undoDraftEdit", "deleteProfile", "preferences", "followSuburb", "followArtist", "listenReceipt", "inboxRead", "recordingDetails", "appeal", "resolveAppeal", "revokeSession", "revokeMyDevice", "grantFounder", "revokeGrant", "workspaceSave", "workspaceRemove", "workspaceAgree"];
    static readonly HashSet<string> ExperienceReads = ["draftHandoff", "promotionPermissions", "duetCandidates", "reminderPlan", "reminderDue", "listings", "cityNominations", "remixPermissions", "queue", "growth", "credits", "seasons", "rematches", "reviewSignals", "guestPasses", "relayStems", "crewActivity", "beatPoll", "practice", "deleteProfilePreview", "experience", "discovery", "inbox", "recap", "myReports", "mySessions", "exportProfile", "pilotDashboard", "benefits", "workspace", "rules"];
    CommunityPreferences Preferences(string id) => Experience.Preferences.FirstOrDefault(p => p.ProfileId == id) ?? new() { ProfileId = id };
    CommunityPreferences SavedPreferences(string id)
    {
        var p = Experience.Preferences.FirstOrDefault(x => x.ProfileId == id);
        if (p != null) return p;
        p = new() { ProfileId = id }; Experience.Preferences.Add(p); return p;
    }
    void Audit(Session s, string action, string subject, string reason = "")
    {
        Experience.Audit.Add(new() { ActorId = s.ProfileId, Action = action, SubjectId = subject, Reason = reason, At = Now });
        // Local pilot has bounded storage; retained outcomes remain in their records.
        if (Experience.Audit.Count > 10000) Experience.Audit.RemoveRange(0, Experience.Audit.Count - 10000);
    }
    bool VisibleRecording(TerritoryRecording r, string? viewer) => !r.Removed && !Blocked(viewer, r.ProfileId) && (viewer == null || Preferences(viewer).ExplicitContent || !r.Explicit);
    object ExperienceCommand(string action, Session s, JsonElement a, string token)
    {
        switch (action)
        {
            case "withdrawReferral":Experience.Referrals.RemoveAll(r=>r.ProfileId==s.ProfileId);return new{withdrawn=true};
            case "followListing":{string id=S(a,"id");var l=Experience.Listings.Find(l=>l.Id==id)??throw new InvalidDataException("Listing unavailable.");var p=SavedPreferences(s.ProfileId);p.SavedListings.Remove(id);if(B(a,"follow")){if(!ListingLive(l)||p.SavedListings.Count>=200)throw new InvalidOperationException("Save up to 200 available listings.");p.SavedListings.Add(id);}return new{saved=p.SavedListings.Contains(id)};}
            case "draftHandoff":return DraftHandoff(s,a);
            case "promotionPermissions":return PromotionPermissions(s,a);
            case "agreePromotion":return AgreePromotion(s,a);
            case "duetCandidates":return new{enabled=Preferences(s.ProfileId).DuetMatching,artists=store.Data.Profiles.Where(p=>Preferences(s.ProfileId).DuetMatching&&p.Id!=s.ProfileId&&!p.Deleted&&Preferences(p.Id).DuetMatching&&!Blocked(s.ProfileId,p.Id)&&!Blocked(p.Id,s.ProfileId)).Take(50).Select(Artist)};
            case "listings": return Listings(s,a);
            case "saveListing": return SaveListing(s,a);
            case "listingAction": return ListingAction(s,a);
            case "correctListing": return CorrectListing(s,a);
            case "resolveCorrection": return ResolveCorrection(s,a);
            case "cityNominations": return CityNominations(s);
            case "nominateCity": return NominateCity(s,a);
            case "remixPermissions": return RemixPermissions(s);
            case "grantRemix": return GrantRemix(s,a);
            case "attachRemix": return AttachRemix(s,a);
            case "revokeRemix": return RevokeRemix(s,a);
            case "withdrawContribution": return WithdrawContribution(s,a);
            case "reminderPlan": case "reminderDue": case "queue": case "saveQueue": case "createLink": case "acceptLink": case "revokeLink": case "growth": case "activateReferral": case "credits": case "inviteCredit": case "replyCredit": case "exposure": case "archiveSeason": case "seasons": case "deliverNotices": return ProgressCommand(action,s,a);
            case "rematches": return Rematches(s);
            case "createRematch": return CreateRematch(s,a);
            case "replyRematch": return ReplyRematch(s,a);
            case "reviewSignals": return ReviewSignals(s);
            case "recordRiskReview": return RecordRiskReview(s,a);
            case "createGuestPass": return CreateGuestPass(s,a);
            case "acceptGuestPass": return AcceptGuestPass(s,a);
            case "revokeGuestPass": return RevokeGuestPass(s,a);
            case "guestPasses": return GuestPasses(s,a);
            case "attachStem": return AttachStem(s,a);
            case "removeStem": return RemoveStem(s,a);
            case "relayStems": return RelayStems(s,a);
            case "setCrewRole": return SetCrewRole(s,a);
            case "crewActivity": return CrewActivity(s);
            case "beatVote": return BeatPoll(s,a,true);
            case "beatPoll": return BeatPoll(s,a,false);
            case "practice": return Practice(s);
            case "editDraft": return EditDraft(s,a,false);
            case "undoDraftEdit": return EditDraft(s,a,true);
            case "deleteProfilePreview": return DeletionPreview(s);
            case "deleteProfile": return DeleteProfile(s,a);
            case "experience": return new { preferences = Preferences(s.ProfileId), benefits = Benefits(s), rulesVersion = "1.0", localOnly = true, paymentsEnabled = false };
            case "preferences":
            {
                var p = SavedPreferences(s.ProfileId);
                bool Flag(string key, bool current) => a.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : current;
                p.ShareCrewListening=Flag("shareCrewListening",p.ShareCrewListening);if(!p.ShareCrewListening)Experience.Audit.RemoveAll(e=>e.ActorId==s.ProfileId&&e.Action=="crew-listen");
                p.DuetMatching=Flag("duetMatching",p.DuetMatching);
                p.SaveQueue=Flag("saveQueue",p.SaveQueue);p.Measurement=Flag("measurement",p.Measurement);p.WelcomePrompts=Flag("welcomePrompts",p.WelcomePrompts);p.EventReminders=Flag("eventReminders",p.EventReminders);
                if(!p.SaveQueue)Experience.Queues.RemoveAll(q=>q.ProfileId==s.ProfileId);if(!p.Measurement)Experience.Exposures.RemoveAll(e=>e.ProfileId==s.ProfileId);
                string zone=S(a,"timeZone",p.TimeZone);try{TimeZoneInfo.FindSystemTimeZoneById(zone);}catch{throw new InvalidDataException("Choose a supported time zone.");}p.TimeZone=zone;p.DigestHours=(int)N(a,"digestHours",p.DigestHours);if(p.DigestHours is not (24 or 168))throw new InvalidDataException("Choose daily or weekly digests.");
                p.RematchInvites=Flag("rematchInvites",p.RematchInvites);
                if(!p.RematchInvites||!p.DuetMatching)foreach(var invite in Experience.Rematches.Where(r=>r.RecipientId==s.ProfileId&&r.Status=="pending"&&(r.Duet?!p.DuetMatching:!p.RematchInvites)))invite.Status="declined";
                p.CrownAlerts = Flag("crownAlerts", p.CrownAlerts); p.ChallengerDigest = Flag("challengerDigest", p.ChallengerDigest); p.CrewUpdates = Flag("crewUpdates", p.CrewUpdates);
                p.PracticeHistory = Flag("practiceHistory",p.PracticeHistory); p.ListeningHistory = Flag("listeningHistory", p.ListeningHistory); p.ExplicitContent = Flag("explicitContent", p.ExplicitContent); p.LowData = Flag("lowData", p.LowData); p.ReducedMotion = Flag("reducedMotion", p.ReducedMotion);
                if (!p.ListeningHistory) { Experience.Listens.RemoveAll(x => x.ProfileId == s.ProfileId); p.LastRecordingId = ""; p.LastPosition = 0; }
                string view = S(a, "mapView", p.MapView); if (view is not ("map" or "list")) throw new InvalidDataException("Choose Map or List."); p.MapView = view;
                string theme = S(a, "theme", p.Theme); if (theme is not ("mint" or "gold" or "violet" or "mono")) throw new InvalidDataException("Choose a theme from the palette."); p.Theme = theme;
                p.QuietStart = Math.Clamp((int)N(a, "quietStart", p.QuietStart), 0, 23); p.QuietEnd = Math.Clamp((int)N(a, "quietEnd", p.QuietEnd), 0, 23);
                return p;
            }
            case "followSuburb":
            {
                string id = catalog.Get(S(a, "territoryId")).Id; var p = SavedPreferences(s.ProfileId);
                p.Suburbs.Remove(id); if (B(a, "follow")) p.Suburbs.Add(id); return p;
            }
            case "followArtist":
            {
                string id = S(a, "profileId"); if (id == s.ProfileId || !store.Data.Profiles.Any(p => p.Id == id && !p.Deleted) || Blocked(s.ProfileId, id)) throw new InvalidDataException("Choose an available artist to follow.");
                var p = SavedPreferences(s.ProfileId); p.Artists.Remove(id); if (B(a, "follow")) { if (p.Artists.Count >= 200) throw new InvalidOperationException("You can follow up to 200 artists."); p.Artists.Add(id); } return p;
            }
            case "listenReceipt": return ListenReceipt(s, a);
            case "inbox": return Inbox(s);
            case "inboxRead": SavedPreferences(s.ProfileId).InboxRead = Now; return Inbox(s);
            case "recap": return Recap(s);
            case "recordingDetails":
            {
                var r = Recording(S(a, "recordingId")); if (r.ProfileId != s.ProfileId) throw new UnauthorizedAccessException("Only this recording's artist can edit its details.");
                r.Genre = S(a, "genre", r.Genre).Trim(); if (!Genres.Contains(r.Genre)) throw new InvalidDataException("Choose a listed genre.");
                r.Credits = S(a, "credits", r.Credits).Trim(); if (r.Credits.Length > 500) throw new InvalidDataException("Keep credits under 500 characters.");
                r.Explicit = B(a, "explicit"); r.AllowShare = B(a, "allowShare"); Audit(s, "recording-details", r.Id); return RecordingPublic(r, s.ProfileId);
            }
            case "myReports": return MyReports(s);
            case "appeal": return Appeal(s, a);
            case "resolveAppeal": return ResolveAppeal(s, a);
            case "mySessions": return MySessions(s, token);
            case "revokeSession":
            {
                string id = S(a, "id"); var match = sessions.FirstOrDefault(x => x.Value.Id == id && x.Value.ProfileId == s.ProfileId);
                if (match.Value == null) throw new InvalidDataException("That session already expired.");
                AfterCommit(() => { sessions.Remove(match.Key); presences.Remove(id); }); Audit(s, "revoke-session", id); return new { ok = true, current = match.Key == token };
            }
            case "revokeMyDevice":
            {
                string id = S(a, "id"); var d = World.Devices.FirstOrDefault(x => x.Id == id && x.ProfileId == s.ProfileId) ?? throw new InvalidDataException("That device is unavailable.");
                d.Approved = false; Audit(s, "revoke-device", id); AfterCommit(() => { foreach (var key in presences.Where(p => p.Value.DeviceId == id && sessions.Values.Any(x => x.Id == p.Key && x.ProfileId == s.ProfileId)).Select(p => p.Key).ToArray()) presences.Remove(key); }); return new { ok = true };
            }
            case "exportProfile": return ExportProfile(s);
            case "pilotDashboard": RequireModerator(s); return PilotDashboard();
            case "benefits": return Benefits(s);
            case "grantFounder": return GrantFounder(s, a);
            case "revokeGrant":
            {
                RequireModerator(s); var grant = Experience.Grants.FirstOrDefault(g => g.Id == S(a, "id")) ?? throw new InvalidDataException("Grant not found.");
                string reason = Clean(S(a, "reason"), 500, "reason"); grant.Revoked ??= Now; Audit(s, "revoke-grant", grant.Id, reason); return new { ok = true };
            }
            case "workspace": return Workspace(s, a);
            case "workspaceSave": return SaveWorkspace(s, a);
            case "workspaceRemove": return RemoveWorkspace(s, a);
            case "workspaceAgree": return AgreeWorkspace(s, a);
            default: throw new InvalidDataException("That community feature is not available.");
        }
    }
    static readonly string[] Genres = ["Unlabelled", "Hip-hop", "R&B", "Pop", "Soul", "Electronic", "Rock", "Spoken word", "Other"];
    object Discovery(JsonElement a, string token)
    {
        Session? s = null; try { s = Authenticate(token); } catch (UnauthorizedAccessException) { }
        string area = S(a, "territoryId"), genre = S(a, "genre"), order = S(a, "order", "new");
        var entries = World.Recordings.Where(r => VisibleRecording(r, s?.ProfileId) && (area.Length == 0 || r.TerritoryId == area) && (genre.Length == 0 || r.Genre == genre));
        if (order == "newcomers") entries = entries.Where(r => r.Created >= Now.AddDays(-14));
        string rotation=Now.ToString("yyyy-MM-dd-HH",System.Globalization.CultureInfo.InvariantCulture);
        string Key(TerritoryRecording r)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(World.Id+rotation+r.Id)));
        var tracks = order == "votes" ? entries.OrderByDescending(r => Votes(r.Id)).ThenBy(r => r.Created) : order=="newcomers"?entries.OrderBy(Key):entries.OrderByDescending(r => r.Created).ThenBy(r => r.Id);
        return new { tracks = tracks.Take(order=="newcomers"?6:100).Select(r => RecordingPublic(r, s?.ProfileId)), genres = Genres, order, officialScoreUnaffected = true, rotation, selectionRule="Newcomer shelf: six eligible tracks from the last 14 days, SHA-256 order by world/hour/track. Actual listening exposure is not guaranteed." };
    }
    object ListenReceipt(Session s, JsonElement a)
    {
        var p = Preferences(s.ProfileId); if (!p.ListeningHistory) return new { saved = false };
        var r = Recording(S(a, "recordingId")); if (!VisibleRecording(r, s.ProfileId)) throw new InvalidDataException("This recording is unavailable.");
        double seconds = N(a, "seconds"); if (!double.IsFinite(seconds) || seconds < 0 || seconds > r.Duration + 1) throw new InvalidDataException("Invalid playback position.");
        p.LastRecordingId = r.Id; p.LastPosition = Math.Min(seconds, r.Duration);
        var existing = Experience.Listens.FirstOrDefault(x => x.ProfileId == s.ProfileId && x.RecordingId == r.Id && x.At.Date == Now.Date);
        if (existing == null) Experience.Listens.Add(new() { ProfileId = s.ProfileId, RecordingId = r.Id, At = Now, Seconds = seconds }); else { existing.Seconds = Math.Max(existing.Seconds, seconds); existing.At = Now; }
        Experience.Listens.RemoveAll(x => x.At < Now.AddDays(-28)); if (Experience.Listens.Count > 20000) Experience.Listens.RemoveRange(0, Experience.Listens.Count - 20000);
        if(p.ShareCrewListening&&seconds>=10&&r.ProfileId!=s.ProfileId&&CrewFor(s.ProfileId) is {} crew&&CrewFor(r.ProfileId)?.Id==crew.Id&&!Experience.Audit.Any(e=>e.Action=="crew-listen"&&e.ActorId==s.ProfileId&&e.Reason==r.Id&&e.At.Date==Now.Date))Audit(s,"crew-listen",crew.Id,r.Id);
        return new { saved = true };
    }
    object Inbox(Session s)
    {
        var p = Preferences(s.ProfileId); var followed = p.Suburbs.Append(Profile(s).HomeTerritoryId).ToHashSet(); var since = Now.AddDays(-14);
        var events = new List<(string id, string kind, string title, string territoryId, string recordingId, DateTime at)>();
        if (p.CrownAlerts) foreach (var crown in World.Crowns.Where(c => c.Since >= since && followed.Contains(c.TerritoryId)))
        { var r = World.Recordings.Find(x => x.Id == crown.RecordingId); if (r != null && VisibleRecording(r, s.ProfileId)) events.Add(("crown-" + r.Id + "-" + crown.Since.Ticks, "crown", catalog.Get(crown.TerritoryId).Name + " · " + (crown.ArtistName.Length > 0 ? crown.ArtistName : "A new champion"), crown.TerritoryId, r.Id, crown.Since)); }
        if(p.WelcomePrompts)
        {
            var first=World.Recordings.Where(r=>r.ProfileId==s.ProfileId&&!r.Removed).OrderBy(r=>r.Created).FirstOrDefault();
            if(first!=null)events.Add(("milestone-published-"+first.Id,"milestone","Your first published track. Thanks for adding your voice.",first.TerritoryId,first.Id,first.Created));
            var audience=Experience.Listens.Where(x=>x.ProfileId!=s.ProfileId&&x.Seconds>=10&&x.At>=Now.AddDays(-28)&&World.Recordings.Any(r=>r.Id==x.RecordingId&&r.ProfileId==s.ProfileId&&!r.Removed)).GroupBy(x=>x.ProfileId).Select(g=>g.OrderBy(x=>x.At).First()).OrderBy(x=>x.At).ToArray();
            foreach(int target in new[]{1,10})if(audience.Length>=target)events.Add(("milestone-listeners-"+target,"milestone",target==1?"Someone spent time with your music. Your first listener in the past 28 days.":"Ten different people spent time with your music in the past 28 days.","","",audience[target-1].At));
        }
        foreach (var i in World.Invites.Where(i => i.RecipientId == s.ProfileId && PendingInvite(i))) events.Add(("invite-" + i.Id, "crew", "Invitation to [" + World.Crews.Single(c => c.Id == i.CrewId).Name + "]", "", "", i.Created));
        if (p.CrewUpdates && CrewFor(s.ProfileId) is {} crew) foreach (var item in Experience.Items.Where(i => i.CrewId == crew.Id && i.Updated >= since && i.Status != "removed" && CanReadItem(s, i))) events.Add(("item-" + item.Id + "-" + item.Revision, "crew", item.Title, item.TerritoryId, "", item.Updated));
        foreach(var r in Experience.Rematches.Where(r=>r.RecipientId==s.ProfileId&&r.Status=="pending"&&r.Expires>Now&&RematchAvailable(r)))events.Add(("rematch-"+r.Id,"rematch",r.Title,"","",r.Created));
        foreach(var l in Experience.Listings.Where(l=>p.SavedListings.Contains(l.Id)))events.Add(("listing-"+l.Id+"-"+l.Revision+"-"+l.Status,"listing",ListingLive(l)?l.Title+" · Saved local listing":"A saved listing was removed, expired or is awaiting reapproval",l.TerritoryId,"",l.Expires<Now&&l.Expires>l.Updated?l.Expires.Value:l.Updated));
        foreach(var n in Experience.Notices.Where(n=>n.ProfileId==s.ProfileId&&n.Delivered!=null&&(n.Kind!="session"||Experience.Items.Any(i=>i.Id==n.SubjectId&&i.Revision==n.Revision&&i.Status is not ("cancelled" or "removed")&&CanReadItem(s,i)))))events.Add((n.Id,n.Kind,n.Title,"","",n.Delivered!.Value));
        foreach(var c in Experience.Credits.Where(c=>c.ProfileId==s.ProfileId&&c.Accepted==null&&c.Withdrawn==null&&World.Recordings.Any(r=>r.Id==c.RecordingId&&!r.Removed)))events.Add(("credit-"+c.Id,"credit","Review your proposed "+c.Role+" credit","",c.RecordingId,c.Created));
        return new { items = events.OrderByDescending(x => x.at).Take(100).Select(x => new { x.id, x.kind, x.title, x.territoryId, x.recordingId, x.at, unread = x.at > p.InboxRead }), delivery = "in-app", quietStart = p.QuietStart, quietEnd = p.QuietEnd };
    }
    object Recap(Session s)
    {
        var p = Preferences(s.ProfileId); var listens = Experience.Listens.Where(x => x.ProfileId == s.ProfileId && x.Seconds >= 10 && x.At >= Now.AddDays(-28)).ToArray();
        return new { enabled = p.ListeningHistory, periodDays = 28, tracksHeard = listens.Select(x => x.RecordingId).Distinct().Count(), listeningDays = listens.Select(x => x.At.Date).Distinct().Count(), uniqueListeners = Experience.Listens.Where(x=>x.ProfileId!=s.ProfileId&&x.Seconds>=10&&x.At>=Now.AddDays(-28)&&World.Recordings.Any(r=>r.Id==x.RecordingId&&r.ProfileId==s.ProfileId&&!r.Removed)).Select(x=>x.ProfileId).Distinct().Count(), published = World.Recordings.Count(x => x.ProfileId == s.ProfileId && !x.Removed), currentCrowns = World.Crowns.Count(x => x.Until == null && World.Recordings.Any(r => r.Id == x.RecordingId && r.ProfileId == s.ProfileId)), votesPlaced = World.Votes.Count(v => v.ProfileId == s.ProfileId), last = World.Recordings.FirstOrDefault(r => r.Id == p.LastRecordingId && VisibleRecording(r, s.ProfileId)) is {} r ? RecordingPublic(r, s.ProfileId) : null, position = p.LastPosition };
    }
}
