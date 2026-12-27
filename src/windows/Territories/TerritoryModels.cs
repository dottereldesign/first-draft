namespace MusicLab;

public sealed class TerritoryWorld
{
    public CommunityExperience Experience { get; set; } = new();
    public string CityId { get; set; } = "nz-christchurch";
    public string CityName { get; set; } = "Christchurch";
    public string CountryName { get; set; } = "New Zealand";
    public int CrownRulesVersion { get; set; }
    public List<Crew> Crews { get; set; } = [];
    public List<CrewMembership> Memberships { get; set; } = [];
    public List<CrewInvite> Invites { get; set; } = [];
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string BoundaryVersion { get; set; } = "linz-christchurch-2026-09-05";
    public List<TerritoryRecording> Recordings { get; set; } = [];
    public List<TerritoryVote> Votes { get; set; } = [];
    public List<TerritoryCrown> Crowns { get; set; } = [];
    public List<TerritoryReport> Reports { get; set; } = [];
    public List<TerritoryBlock> Blocks { get; set; } = [];
    public List<TerritoryDevice> Devices { get; set; } = [];
    public List<TerritoryUpload> Uploads { get; set; } = [];
}

public sealed class TerritoryRecording
{
    public string LowDataFile { get; set; } = "";
    public string Genre { get; set; } = "Unlabelled";
    public string Credits { get; set; } = "";
    public bool Explicit { get; set; }
    public bool AllowShare { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string Title { get; set; } = "";
    public string BeatId { get; set; } = "";
    public string OriginalFile { get; set; } = "";
    public string MixFile { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string MixSha256 { get; set; } = "";
    public double Duration { get; set; }
    public VocalSettings Voice { get; set; } = new();
    public string EntryRoute { get; set; } = "home";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public bool Removed { get; set; }
}
public sealed class TerritoryVote
{
    public string ProfileId { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public DateTime Updated { get; set; } = DateTime.UtcNow;
}
public sealed class TerritoryCrown
{
    public string ArtistName { get; set; } = "";
    public string CrewId { get; set; } = "";
    public string CrewName { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public DateTime Since { get; set; } = DateTime.UtcNow;
    public DateTime? Until { get; set; }
}
public sealed class Crew
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime? Disbanded { get; set; }
}
public sealed class CrewMembership
{
    public bool Organiser { get; set; }
    public string CrewId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public bool Leader { get; set; }
    public DateTime Joined { get; set; }
    public DateTime? Left { get; set; }
}
public sealed class CrewInvite
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CrewId { get; set; } = "";
    public string SenderId { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime Expires { get; set; }
    public string Status { get; set; } = "pending";
}
public sealed class TerritoryReport
{
    public DateTime? Resolved { get; set; }
    public string Response { get; set; } = "";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ReporterId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public string Resolution { get; set; } = "";
}
public sealed class TerritoryBlock
{
    public string ProfileId { get; set; } = "";
    public string BlockedProfileId { get; set; } = "";
}
public sealed class TerritoryDevice
{
    // Retain newer library fields across edits and backup restores.
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,System.Text.Json.JsonElement>? AdditionalData { get; set; }
    public string Id { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public bool Approved { get; set; }
    public DateTime? ApprovedAt { get; set; }
}
public sealed class TerritoryUpload
{
    public double BeatGain { get; set; } = 0.7;
    public double VocalGain { get; set; } = 1;
    public double TrimStart { get; set; }
    public double TrimEnd { get; set; } = 30;
    public List<TerritoryDraftEdit> Edits { get; set; } = [];
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string BeatId { get; set; } = "";
    public string Title { get; set; } = "";
    public string EntryRoute { get; set; } = "";
    public VocalSettings Voice { get; set; } = new();
    public DateTime Started { get; set; } = DateTime.UtcNow;
    public DateTime? Captured { get; set; }
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = "";
    public double Offset { get; set; }
}
public sealed class TerritoryDraftEdit
{
    public VocalSettings Voice { get; set; } = new();
    public double BeatGain { get; set; }
    public double VocalGain { get; set; }
    public double TrimStart { get; set; }
    public double TrimEnd { get; set; }
}
