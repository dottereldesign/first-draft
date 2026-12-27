namespace MusicLab;

// These records belong to the local world and travel with its ordinary backup.
// Never store location fixes, identity tokens or payment credentials here.
public sealed class CommunityExperience
{
    public List<CommunityQueue> Queues { get; set; } = [];
    public List<CommunityLink> Links { get; set; } = [];
    public List<CommunityReferral> Referrals { get; set; } = [];
    public List<CommunityNotice> Notices { get; set; } = [];
    public List<CommunityCredit> Credits { get; set; } = [];
    public List<CommunityExposure> Exposures { get; set; } = [];
    public List<CommunitySeason> Seasons { get; set; } = [];
    public List<CommunityRemixPermission> RemixPermissions { get; set; } = [];
    public List<CommunityListing> Listings { get; set; } = [];
    public List<CommunityCorrection> Corrections { get; set; } = [];
    public List<CommunityNomination> Nominations { get; set; } = [];
    public List<CommunityPromotionConsent> PromotionConsents { get; set; } = [];
    public List<CommunityRematch> Rematches { get; set; } = [];
    public List<CommunityGuestPass> GuestPasses { get; set; } = [];
    public List<CommunityStem> Stems { get; set; } = [];
    public List<CommunityBeatVote> BeatVotes { get; set; } = [];
    public int LastFounderSeat { get; set; }
    public List<string> ErasureFiles { get; set; } = [];
    public List<CommunityPreferences> Preferences { get; set; } = [];
    public List<CommunityListen> Listens { get; set; } = [];
    public List<CommunityAudit> Audit { get; set; } = [];
    public List<CommunityAppeal> Appeals { get; set; } = [];
    public List<CommunityGrant> Grants { get; set; } = [];
    public List<CommunityWorkspaceItem> Items { get; set; } = [];
    public List<CommunityAgreement> Agreements { get; set; } = [];
}
public sealed class CommunityGuestPass
{
    public bool Contribute { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ItemId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime Expires { get; set; }
    public DateTime? Accepted { get; set; }
    public DateTime? Revoked { get; set; }
}
public sealed class CommunityStem
{
    public string PermissionId { get; set; } = "";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ItemId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string SourceUploadId { get; set; } = "";
    public string File { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Title { get; set; } = "";
    public double Duration { get; set; }
    public DateTime Created { get; set; }
}
public sealed class CommunityBeatVote
{
    public string ItemId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string BeatId { get; set; } = "";
}

public sealed class CommunityPreferences
{
    public bool ShareCrewListening { get; set; }
    public bool DuetMatching { get; set; }
    public bool SaveQueue { get; set; }
    public bool Measurement { get; set; }
    public bool WelcomePrompts { get; set; }
    public bool EventReminders { get; set; }
    public string TimeZone { get; set; } = "Pacific/Auckland";
    public int DigestHours { get; set; } = 24;
    public DateTime? LastDigest { get; set; }
    public bool RematchInvites { get; set; }
    public string ProfileId { get; set; } = "";
    public List<string> SavedListings { get; set; } = [];
    public List<string> Suburbs { get; set; } = [];
    public List<string> Artists { get; set; } = [];
    public bool CrownAlerts { get; set; }
    public bool ChallengerDigest { get; set; }
    public bool CrewUpdates { get; set; }
    public bool ListeningHistory { get; set; }
    public bool PracticeHistory { get; set; }
    public bool ExplicitContent { get; set; } = true;
    public bool LowData { get; set; }
    public bool ReducedMotion { get; set; }
    public string Theme { get; set; } = "mint";
    public string MapView { get; set; } = "map";
    public string LastRecordingId { get; set; } = "";
    public double LastPosition { get; set; }
    public DateTime InboxRead { get; set; }
    public int QuietStart { get; set; } = 22;
    public int QuietEnd { get; set; } = 8;
}

public sealed class CommunityListen
{
    public string ProfileId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public DateTime At { get; set; }
    public double Seconds { get; set; }
}
public sealed class CommunityAudit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ActorId { get; set; } = "";
    public string Action { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime At { get; set; }
}
public sealed class CommunityAppeal
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string ReportId { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Outcome { get; set; } = "";
    public string Response { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime? Resolved { get; set; }
}
public sealed class CommunityGrant
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string Benefit { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Source { get; set; } = "local-pilot";
    public DateTime Created { get; set; }
    public DateTime? Revoked { get; set; }
    public int Seat { get; set; }
}
public sealed class CommunityWorkspaceItem
{
    public string PublishedFile { get; set; } = "";
    public int PublishedRevision { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OwnerId { get; set; } = "";
    public string CrewId { get; set; } = "";
    public string Kind { get; set; } = "practice";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public string BeatId { get; set; } = "";
    public string Visibility { get; set; } = "private";
    public string Status { get; set; } = "draft";
    public DateTime Created { get; set; }
    public DateTime Updated { get; set; }
    public DateTime? Starts { get; set; }
    public int Revision { get; set; } = 1;
    public List<string> Participants { get; set; } = [];
}
public sealed class CommunityAgreement
{
    public string ItemId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public int Revision { get; set; }
    public string Credit { get; set; } = "";
    public string Scope { get; set; } = "";
    public DateTime At { get; set; }
}
